using SekoBot.Config;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// Gathering mobs before fighting them (the game spawns them in threes; hitting one brings the
/// whole group). The first group is the one worth most (experience for the time to kill, a little
/// less for every metre away) within 15 m; the next ones only come from around that first group
/// (PullAreaMetres from it), so the bot gathers one area instead of being led further and further
/// away. A group is hit until it comes after us, then on to the next — the ones behind follow.
/// Fighting starts when PullMaxMobs are after us, when HP falls below PullMinHp, or when no group
/// is left in the area; then everything is fought together (area skills hit them all).
/// </summary>
internal sealed partial class Brain
{
    /// <summary>Groups this close (world units) are gathered.</summary>
    internal const double PullRange = 1500;

    private readonly Dictionary<int, TimeSpan> _pulled = [];
    /// <summary>Groups of <see cref="_pulled"/> left for not waking up or not being reached (or let go for the walk home):
    /// these wait <see cref="PullBesideRetryMs"/> even right beside us; a group that came doesn't.</summary>
    private readonly HashSet<int> _pulledQuiet = [];
    private int _pullGroup;
    private TimeSpan _pullHitSince = Never;
    /// <summary>Since when walking to the group being pulled hasn't got us closer: one we can't get
    /// to (behind a wall, on a ledge) is given up after <see cref="PullWalkMs"/> without coming
    /// <see cref="PullProgress"/> closer (recorded: 18 of 23 gatherings in an evening gave a group up
    /// after a flat 4 s, also ones only a detour away), and after <see cref="PullWalkMaxMs"/> anyway.</summary>
    private TimeSpan _pullWalkSince = Never, _pullWalkStarted = Never;
    private double _pullClosest = double.MaxValue;
    internal const int PullWalkMs = 4000, PullWalkMaxMs = 12000;
    /// <summary>The last tick spent walking to the group; a longer gap than <see cref="PullPausedMs"/>: something else came between.</summary>
    private TimeSpan _pullWalkTickAt = Never;
    internal const int PullPausedMs = 1500;
    /// <summary>How much nearness counts when the first group is chosen (world units): a group this far is worth
    /// half as much as one next to us (was 1000 — seen by the user: off to a far group with one right beside).</summary>
    internal const double PullNearWeight = 250;
    /// <summary>A first group straight behind us is worth this much less than the same one ahead (it turned round for one about as good).</summary>
    internal const double PullTurn = 0.5;
    private TimeSpan _pullHeldToldAt = Never;

    /// <summary>The least HP a group right beside us is gathered with: the setting less 25 points, never under 45 %.</summary>
    internal static double BesideMinHp(BotProfile p) => Math.Max(0.45, p.PullMinHp - 0.25);
    /// <summary>With less HP than the setting, a group beside is gathered only while this many mobs (or fewer) are after us.</summary>
    internal const int BesideMaxChasing = 3;
    internal const double PullProgress = 150;
    /// <summary>A group that couldn't be reached is left this long.</summary>
    internal const int PullUnreachableMs = 300_000;
    /// <summary>With mobs already after us, the next group is gone for only this close (world units,
    /// 10 m): recorded in the game, half the gatherings walked 5–11 s for 1–3 more mobs while the
    /// ones gathered hit our back; fighting them right away is quicker.</summary>
    internal const double PullNextWithChasers = 1000;
    /// <summary>Only this many (or fewer) after us and HP good (<see cref="FewMinHp"/>): a group that came and lay down again a moment
    /// ago is gathered up to <see cref="PullNextWithChasers"/>, not only beside us (the user, 2026-12-24: a third of the fights were
    /// with 1–3 mobs; in the trial 4 % more mobs an hour). Going further than that with mobs after us brought nothing.</summary>
    internal const int FewChasing = 3;
    internal const double FewMinHp = 0.75;
    private bool _few;
    /// <summary>This many mobs (or fewer) left after us and none here to hit: the next group is gone for.</summary>
    internal const int LeftoverMobs = 2;
    private bool _pulling;
    /// <summary>For the log (<see cref="MeterTick"/>): how many gatherings, how long, with how many mobs at the end.</summary>
    private TimeSpan _gatherFrom = Never, _gatherSeen;
    private int _gathers, _gatherMobs, _gatherChasing;
    private double _gatherSec;
    /// <summary>The middle of the first group gathered: the next ones come from around it.</summary>
    private Memory.Vec3? _pullAnchor;

    // ── How many to gather: learned from how the fights went ──

    /// <summary>A fight that took HP below this: gather fewer next time.</summary>
    internal const double PullDangerHp = 0.40;
    /// <summary>A fight that kept HP above this: one more next time (up to PullMaxMobs).</summary>
    internal const double PullSafeHp = 0.70;
    /// <summary>Never fewer than this.</summary>
    internal const int PullMinMobs = 3;
    /// <summary>A map this character hasn't learned yet starts with this many (safe for a weak
    /// character; a strong one is up to its best within a few easy fights).</summary>
    internal const int PullStartMobs = 6;

    /// <summary>Where the mobs on us came from (told with a danger).</summary>
    internal Joiners Joiners { get; } = new();

    /// <summary>How many to gather now (0: not set yet → PullMaxMobs).</summary>
    private int _pullCap;
    /// <summary>The map _pullCap was taken from (the character's learned number for it).</summary>
    private string? _pullMap;
    private double _fightLowHp = 1;

    /// <summary>Set when something learned went into the profile (to be saved with the character).</summary>
    public bool ProfileChanged { get; set; }

    /// <summary>A new number learned for this map: kept in the profile (a new dictionary, as the
    /// window may be saving the old one at the same time).</summary>
    private void KeepPullCap(BotProfile p)
    {
        if (string.IsNullOrEmpty(_pullMap))
            return;
        p.PullLearned = new Dictionary<string, int>(p.PullLearned) { [_pullMap] = _pullCap };
        if (_pullPlace is { } at)
            // The newest last; those not farmed at for long go.
            p.PullPlaces = [.. p.PullPlaces.Where(o => !SamePlace(o, _pullMap, at)).TakeLast(MostPlaces - 1), new PullPlace(_pullMap, at.X, at.Y, _pullCap, _pullHard)];
        ProfileChanged = true;
    }
    private int _fightMostAttackers;
    /// <summary>The place farmed at (metres) and the number of mobs that went wrong there (0: none yet).</summary>
    private (int X, int Y)? _pullPlace;
    private int _pullHard;
    private const int MostPlaces = 20;

    private static bool SamePlace(PullPlace place, string map, (int X, int Y) at) => FarmPlaces.Same(place.Map, place.X, place.Y, map, at.X, at.Y);

    /// <summary>Easy fights in a row (with about as many as allowed); <see cref="PullEasyToRaise"/> of them raise the number by one.</summary>
    private int _easyFights;
    internal const int PullEasyToRaise = 2;
    /// <summary>Up to the number that went wrong here before: this many easy fights (the user 2026-12-24: the number went up and
    /// down all night, 70 times lowered in two days; worked out: a third fewer bad fights, as many mobs an hour).</summary>
    internal const int PullEasyToHard = 4;
    /// <summary>The last time a fight took HP below <see cref="PullDangerHp"/>.</summary>
    private TimeSpan _dangerAt = Never;
    private bool _fightLowered;
    /// <summary>After a danger the number gathered isn't raised for this long.</summary>
    internal const int PullCalmMs = 180_000;

    /// <summary>How many mobs are gathered at most now (lowered after a fight that went badly).</summary>
    public int PullCap(BotProfile p) => _saving ? Math.Min(_lastPotions ? LastMobs : SavingMobs, LearntCap(p)) : LearntCap(p);

    /// <summary>A character that can take only this many (or fewer): groups are chosen by how many would come, too.</summary>
    /// <remarks>2027-01-01, five characters: 94 of 129 dangers came with the number at 3 or 4, nearly all with 2–9 more on it
    /// than that: a three was gone for with two others lying right beside it.</remarks>
    internal const int WeakCap = 5;
    /// <summary>A sleeping group this close to the one hit (world units, 3 m) is woken with it by the swings.</summary>
    internal const double WokenWith = 300;

    /// <summary>How many come when <paramref name="group"/> is hit: its own and the sleeping ones right beside it.</summary>
    internal static int WouldCome(IReadOnlyList<TargetInfo> targets, IEnumerable<TargetInfo> group)
    {
        var own = group.ToList();
        return own.Count + targets.Count(t => !t.AttacksMe && t.Group != own[0].Group && t.Position is { } at
            && own.Any(m => m.Position is { } here && here.DistanceXY(at) <= WokenWith));
    }

    /// <summary>A group hit this recently: those of it still asleep are on their way (seen: woken one by one within 3 s).</summary>
    private const int StillComingMs = 4000;

    /// <summary>The rest of the groups just hit, not after us yet but about to be (those <see cref="WouldCome"/> counts with
    /// <paramref name="next"/> left out). Without them a second three was gone for as soon as one of the first was awake.</summary>
    private int StillComing(GameState state, IEnumerable<TargetInfo> next)
    {
        var own = next.ToList();
        return state.Targets.Count(t => !t.AttacksMe && _pulled.TryGetValue(t.Group, out var when) && state.Time - when <= Ms(StillComingMs)
            && !_pulledQuiet.Contains(t.Group)
            && !(t.Position is { } at && own.Any(m => m.Position is { } here && here.DistanceXY(at) <= WokenWith)));
    }

    private int LearntCap(BotProfile p) => _pullCap is > 0 ? Math.Min(_pullCap, p.PullMaxMobs) : p.PullMaxMobs;

    /// <summary>
    /// Watches each fight with several mobs on us: when it is over (nothing attacks us any more),
    /// a fight that took HP below 40 % lowers the number gathered by 2 (not under 3); one that kept
    /// HP above 70 % with about as many as allowed raises it by 1 again (up to the setting).
    /// </summary>
    private void LearnPullSize(GameState state, BotProfile p, List<BotAction> actions)
    {
        // What this character learned on this map before (another day, another SekoBot).
        (int X, int Y)? place = state.Home is { } home ? ((int)Math.Round(home.X / 100), (int)Math.Round(home.Y / 100)) : null;
        bool moved = place is { } now && (_pullPlace is not { } before || !FarmPlaces.Same("", now.X, now.Y, "", before.X, before.Y));
        if (state.MapName.Length > 0 && (state.MapName != _pullMap || moved))
        {
            _pullMap = state.MapName;
            _pullPlace = place;
            var known = place is { } at ? p.PullPlaces.LastOrDefault(o => SamePlace(o, state.MapName, at)) : null;
            _pullCap = known?.Cap ?? (p.PullLearned.TryGetValue(state.MapName, out int learned) ? learned : Math.Min(PullStartMobs, p.PullMaxMobs));
            _pullHard = known?.Hard ?? 0;
            _easyFights = 0;
        }
        int attackers = state.Targets.Count(t => t.AttacksMe);
        bool fellFast = _fellFast;
        _fellFast = false;
        // Those that followed us home from a trip weren't gathered: they say nothing about how many can be.
        if (JustBack(state.Time) || _saving) // nor do the small groups while potions are saved
        {
            _fightMostAttackers = 0;
            _fightLowHp = 1;
            _fightLowered = false;
            return;
        }
        // (Got away since HP fell fast: judged even when this one look shows nobody on us.)
        if (attackers > 0 || fellFast)
        {
            // Healed up after a danger with mobs still on us: what goes wrong next is another one. The number was lowered once until
            // nobody attacked any more (2027-01-01: five dangers in two minutes, 10 mobs allowed all along; in the logs 53 of 231
            // dangers were like that, half of them with the next one within three minutes).
            if (_fightLowered && state.Hp >= PullSafeHp && !fellFast)
            {
                _fightLowered = false;
                _fightMostAttackers = 0;
                _fightLowHp = 1;
            }
            _fightMostAttackers = Math.Max(_fightMostAttackers, attackers);
            if (state.Hp is double hp)
                _fightLowHp = Math.Min(_fightLowHp, hp);
            // Lowered at once: running away the fight looked over for a moment and the bad part was lost, the
            // rest then counted as an easy fight (seen: can %25 → "rahat geçti" → 4 mobs → can %23).
            if (!_fightLowered && (_fightLowHp < PullDangerHp || fellFast || _dropping && state.Hp < DropBelow) && _fightMostAttackers >= PullMinMobs && p.PullGroups)
            {
                _dangerAt = state.Time;
                _easyFights = 0;
                _fightLowered = true;
                int cap = PullCap(p);
                if (cap > PullMinMobs)
                {
                    int most = Math.Min(cap, _fightMostAttackers);
                    // Far fewer than gathered: it wasn't their number (a player, a stray strong one). 2026-12-24: 3 mobs once took
                    // the number from 16 to 3, and it took over an hour to come back.
                    if (most * 2 <= cap)
                        _pullCap = Math.Max(PullMinMobs, cap - 2);
                    else
                    {
                        _pullCap = Math.Max(PullMinMobs, most - 2);
                        _pullHard = Math.Max(_pullCap + 1, _pullHard > 0 ? (_pullHard + most) / 2 : most);
                    }
                    KeepPullCap(p);
                    actions.Add(new NoteAction($"{_fightMostAttackers} mobla can %{_fightLowHp * 100:0}'e düştü; bundan sonra en fazla {_pullCap} mob toplanacak."));
                }
            }
            return;
        }
        if (_fightMostAttackers >= PullMinMobs && p.PullGroups)
        {
            int cap = PullCap(p);
            // Raised only well after the last danger.
            // Raised by one after two easy fights in a row, not after each (the user, 2026-12-18: the number went up and
            // down between 5 and 9 all night, and 37 times the fight was left with HP at 30 %).
            bool easy = _fightLowHp > PullSafeHp && cap < p.PullMaxMobs && _fightMostAttackers >= cap - 1
                && state.Time - _dangerAt > Ms(PullCalmMs);
            _easyFights = easy ? _easyFights + 1 : _fightLowHp > PullSafeHp ? _easyFights : 0;
            bool careful = _pullHard > 0 && cap + 1 >= _pullHard;
            if (easy && _easyFights >= (careful ? PullEasyToHard : PullEasyToRaise))
            {
                _easyFights = 0;
                _pullCap = Math.Min(p.PullMaxMobs, cap + 1);
                if (careful)
                    _pullHard = _pullCap + 1; // it can take that many now; on just as slowly
                KeepPullCap(p);
                actions.Add(new NoteAction($"{(careful ? "Dört" : "İki")} dövüş üst üste rahat geçti (can en az %{_fightLowHp * 100:0}); artık en fazla {_pullCap} mob toplanacak{(careful ? " (burada daha önce zorlanılmıştı)" : "")}."));
            }
        }
        _fightMostAttackers = 0;
        _fightLowered = false;
        _fightLowHp = 1;
    }

    private void ResetPull()
    {
        _pullCap = 0;
        _pullMap = null;
        _pullPlace = null;
        _pullHard = 0;
        _fightLowHp = 1;
        _fightMostAttackers = 0;
        _fightLowered = false;
        _easyFights = 0;
        _pulled.Clear();
        _pulledQuiet.Clear();
        _pullGroup = 0;
        _pullHitSince = Never;
        _pullWalkSince = Never;
        _pulling = false;
        _pullAnchor = null;
    }

    /// <summary>The group being walked to let go without counting it as unreachable (the walk home took over).</summary>
    private void DropPull(TimeSpan now)
    {
        if (_pullGroup != 0)
        {
            _pulled[_pullGroup] = now; // not again within the minute, but not left for 5 minutes either
            _pulledQuiet.Add(_pullGroup);
        }
        _pullGroup = 0;
        _pullHitSince = _pullWalkSince = _pullWalkStarted = Never;
        _pullClosest = double.MaxValue;
    }

    /// <summary>A mob hitting us with less HP than this (of its most) is finished before gathering more.</summary>
    internal const double FinishFirstBelow = 0.4;
    /// <summary>A sleeping group this close (world units, 7 m) is gathered even while a mob hits us.</summary>
    internal const double PullBeside = 700;

    /// <summary>A whole sleeping group right beside us (not left a moment ago, inside the area).</summary>
    private bool GroupBeside(GameState state, BotProfile p) =>
        state.Targets.Where(t => t.Group != 0 && !Left(state, t.Group)).GroupBy(t => t.Group)
            .Any(g => g.All(t => !t.AttacksMe && t.Hp >= t.MaxHp) && g.Min(t => t.Distance) <= PullBeside && PullInsideArea(g, p));

    /// <summary>Groups are gathered only this far into the area (its radius), so walking to one — around
    /// whatever is in the way — doesn't take the character over the edge (and home again, half way).</summary>
    internal const double PullInArea = 0.85;

    private bool PullInsideArea(IEnumerable<TargetInfo> group, BotProfile p) =>
        p.LeashMeters <= 0 || _home is not Memory.Vec3 home || Centre(group) is not Memory.Vec3 c ||
        c.DistanceXY(home) <= p.LeashMeters * 100 * PullInArea;

    /// <summary>A group left a moment ago (it didn't wake up, or came and was fought): not gone for again for a
    /// minute — but one right beside us after <see cref="PullBesideRetryMs"/> already (seen: groups 1–7 m away
    /// skipped as "left a moment ago" while the gathering ended). The sleeping rest of a group that came (its woken one
    /// killed already) isn't waited for at all when beside us (the user, 2026-12-21: 190 gatherings a day ended with
    /// 1–3 mobs, the rest of the group asleep within 7 m — a player hits them too).</summary>
    private bool Left(GameState state, int group)
    {
        if (!_pulled.TryGetValue(group, out var when))
            return false;
        bool beside = state.Targets.Where(t => t.Group == group).Select(t => t.Distance).DefaultIfEmpty(double.MaxValue).Min() <= PullBeside;
        if (_few && !_pulledQuiet.Contains(group) &&
            state.Targets.Where(t => t.Group == group).Select(t => t.Distance).DefaultIfEmpty(double.MaxValue).Min() <= PullNextWithChasers)
            return false;
        if (state.Time - when <= Ms(PullBesideRetryMs))
            return !beside || _pulledQuiet.Contains(group);
        return !beside;
    }
    internal const int PullBesideRetryMs = 15_000;

    /// <summary>For the log: how far the nearest whole sleeping group is (why it wasn't gathered can be seen).</summary>
    private string NearestSleeping(GameState state)
    {
        var near = state.Targets.Where(t => t.Group != 0).GroupBy(t => t.Group)
            .Where(g => g.All(t => !t.AttacksMe && t.Hp >= t.MaxHp)).Select(g => (g.Key, Metres: g.Min(t => t.Distance) / 100))
            .OrderBy(g => g.Metres).FirstOrDefault();
        return near.Key == 0 ? "" : $" (en yakın uyuyan grup {near.Metres:0} m{(_pulled.ContainsKey(near.Key) ? ", az önce bırakılmıştı" : "")})";
    }

    private static Memory.Vec3? Centre(IEnumerable<TargetInfo> group)
    {
        var known = group.Where(t => t.Position != null).Select(t => t.Position!.Value).ToList();
        return known.Count == 0 ? null : new Memory.Vec3(known.Average(v => v.X), known.Average(v => v.Y), known.Average(v => v.Z));
    }

    /// <returns>True when this tick was spent gathering.</returns>
    private bool PullTick(GameState state, BotProfile p, List<BotAction> actions, bool refresh, double radius)
    {
        var now = state.Time;
        if (!p.PullGroups || state.Targets.Count == 0 || WantsClean || WantsQuietFor != null)
            return EndPull(actions, null);
        // A preferred Metin stone comes first; gathering would only get in the way.
        if (state.Targets.Any(t => t.Priority && !t.AttacksMe))
            return EndPull(actions, null);
        int chasing = state.Targets.Count(t => t.AttacksMe);
        (_gatherSeen, _gatherChasing) = (now, chasing);
        _few = chasing is > 0 and <= FewChasing && chasing + 3 <= PullCap(p) && !Careful(now) && !(state.Hp < Math.Max(p.PullMinHp, FewMinHp));
        // Home from a trip (or in danger again and again): those that followed first, HP full again, then a small group.
        if (Careful(now) && (state.Hp < BackFromTripHp || chasing >= BackPullMost))
            return EndPull(actions, null);
        // A group right beside us is gathered with less HP too (the user: "keep gathering what is around, leave
        // no mob near"); only the far ones need the full setting. How many is still learned from the fights.
        bool besideOnly = state.Hp is double hpNow && hpNow < p.PullMinHp && hpNow >= BesideMinHp(p) && chasing <= BesideMaxChasing && GroupBeside(state, p);
        if (state.Hp is double hp && hp < p.PullMinHp && !besideOnly)
        {
            // Not starting with too little HP — told (once a minute) when a group is right beside us, so it
            // shows why mobs are cut one by one (it didn't show before).
            if (!_pulling && now - _pullHeldToldAt > Ms(60_000) && GroupBeside(state, p))
            {
                _pullHeldToldAt = now;
                actions.Add(new NoteAction(hp >= BesideMinHp(p)
                    ? $"Yanda uyuyan grup var ama zaten {chasing} mob peşimizde ve can %{hp * 100:0}; önce bunlar kesiliyor."
                    : $"Yanda uyuyan grup var ama can %{hp * 100:0}; yandaki grubu toplamak için en az %{BesideMinHp(p) * 100:0} isteniyor."));
            }
            return EndPull(actions, $"Can azaldı; toplanan {chasing} mob kesiliyor.");
        }
        // An important item lies further off: no more mobs now, those after us are killed and it is gone back for (2026-12-26: a
        // golden key 20 m away was gone after a minute, 14 mobs gathered in the meantime).
        if (chasing > 0 && ImportantFar(state, p) is { Id: not 0 } waits)
            return EndPull(actions, $"⭐ {waits.Name} yerde bekliyor; yeni mob toplanmıyor, peşteki {chasing} mob kesilip ona gidilecek.");
        if (chasing >= PullCap(p))
            return EndPull(actions, $"{chasing} mob toplandı; hepsi birden kesiliyor.");
        // Mobs hitting us right here and hurt: finish them first (recorded: a gathering started
        // again while a mob at 24 % HP was being hit, and the bot walked off and came back).
        // A sleeping group right beside us is gathered all the same while the mob hitting us has much HP
        // left (the user saw a lone mob cut alone with a fine group next to it); one nearly dead is finished.
        if (!_pulling && state.Targets.Any(t => t.AttacksMe && t.Distance <= t.Reach * 1.4 && t.Hp < t.MaxHp &&
                                               (t.Hp < t.MaxHp * FinishFirstBelow || !GroupBeside(state, p))))
            return EndPull(actions, null);
        // Mobs already after us (one walked into us): a new gathering only takes groups right
        // around us — they follow us there anyway; far groups would leave them hitting our back.
        bool startingWithChasers = !_pulling && chasing > 0;
        // The last ones of a fight, none of them here to hit (1–2 left, or only archers shooting
        // from 3 m): on to the next group close by — they follow (recorded: ~11 % of the time went
        // on 1–2 last mobs with a sleeping group within 10 m).
        var after = state.Targets.Where(t => t.AttacksMe).ToList();
        bool leftovers = startingWithChasers && !after.Any(t => t.Distance <= t.Reach * 1.4) &&
                         (after.Count <= LeftoverMobs || after.All(t => t.Ranged));

        foreach (var (pulledGroup, when) in _pulled.ToList())
            if (now - when > Ms(60_000))
            {
                _pulled.Remove(pulledGroup);
                _pulledQuiet.Remove(pulledGroup);
            }

        // The group being pulled has come (one is after us, or hurt): on to the next.
        if (_pullGroup != 0 && state.Targets.Where(t => t.Group == _pullGroup).Any(t => t.AttacksMe || t.Hp < t.MaxHp))
        {
            _pulled[_pullGroup] = now;
            _pulledQuiet.Remove(_pullGroup);
            _pullGroup = 0;
            _pullHitSince = Never;
        }

        double area = Math.Max(1, p.PullAreaMetres) * 100;
        var fresh = state.Targets
            .Where(t => t.Group != 0 && t.Distance <= PullRange * 1.5 && !Left(state, t.Group))
            .GroupBy(t => t.Group)
            .Where(g => g.All(t => !t.AttacksMe && t.Hp >= t.MaxHp))
            .Where(g => g.Key == _pullGroup || PullInsideArea(g, p))
            .Where(g => !besideOnly || g.Min(t => t.Distance) <= PullBeside)
            // The first group within 15 m; the next ones only around the first.
            .Where(g => _pullAnchor is not Memory.Vec3 anchor
                ? g.Min(t => t.Distance) <= (leftovers ? Math.Max(area, PullNextWithChasers) : startingWithChasers ? area : PullRange)
                : g.Min(t => t.Distance) <= area || Centre(g) is Memory.Vec3 c && c.DistanceXY(anchor) <= area)
            .ToList();
        // Mobs after us: the next group only when it is close (else they are fought now).
        if (chasing > 0 && _pullGroup == 0)
            fresh = [.. fresh.Where(g => g.Min(t => t.Distance) <= PullNextWithChasers)];
        bool weak = PullCap(p) <= WeakCap;
        // Few can be taken: no further group that brings more than one over that (the one being hit stays).
        if (weak && chasing > 0)
            fresh = [.. fresh.Where(g => g.Key == _pullGroup || chasing + StillComing(state, g) + WouldCome(state.Targets, g) <= PullCap(p) + 1)];
        if (fresh.Count == 0)
            return EndPull(actions, chasing > 0 ? $"Bu bölgede başka grup yok; toplanan {chasing} mob kesiliyor.{NearestSleeping(state)}" : null);

        double dps = Math.Max(50, state.AttackPower);
        double Worth(IGrouping<int, TargetInfo> g) =>
            g.Sum(t => (t.Exp > 0 ? t.Exp : t.MaxHp * 0.3) / (t.Hp / dps + 1)) / (1 + g.Min(t => t.Distance) / PullNearWeight)
            * (1 - PullTurn * Back(state, g.MinBy(t => t.Distance)!.Position))
            // Alone rather than in a crowd, for one that can take only a few.
            * (weak ? Math.Min(1, Math.Pow((PullCap(p) + 1.0) / WouldCome(state.Targets, g), 2)) : 1);
        // Keep the group being pulled; else the first one by worth, the next ones nearest to us.
        var group = fresh.FirstOrDefault(g => g.Key == _pullGroup)
                    ?? (_pullAnchor == null ? fresh.MaxBy(Worth)! : NextOfRound(state, p, fresh));
        if (group.Key != _pullGroup)
        {
            _pullGroup = group.Key;
            _pullHitSince = Never;
            _pullWalkSince = _pullWalkStarted = now;
            _pullClosest = double.MaxValue;
            _pullAnchor ??= Centre(group);
        }
        if (!_pulling)
        {
            _pulling = true;
            _gatherFrom = now;
            actions.Add(new NoteAction("Gruplar toplanıyor (her üçlüden birine vurulup peşe takılıyor)."));
        }

        var member = group.MinBy(t => t.Distance)!;
        double cx = state.Width / 2.0, cy = state.Height / 2.0;
        double dx = member.Spot.X - cx, dy = member.Spot.Y - cy;
        if (member.Distance <= member.Reach - 10)
        {
            // Next to it: hit it until the group wakes up (a few seconds at most), standing still.
            SetMoves(SteerInReach(state, member, now) ? Towards(dx, dy, radius * 0.35, p) : [], p, actions, refresh);
            SetAttack(true, p, actions, refresh);
            if (_pullHitSince == Never)
                _pullHitSince = now;
            else if (now - _pullHitSince > Ms(3000))
            {
                _pulled[group.Key] = now; // didn't wake up: leave it
                _pulledQuiet.Add(group.Key);
                _pullGroup = 0;
                _pullHitSince = Never;
            }
            if (Phase != BotPhase.Fighting)
                Enter(BotPhase.Fighting, now);
            _wasFighting = true;
        }
        else
        {
            // Walking to this group was cut by something else (a special drop picked up, a sell trip, emptying
            // the bag, a stun): its clocks start again — the time away isn't time spent failing to get there
            // (recorded: groups given up the very second a sell trip came back).
            if (_pullWalkTickAt != Never && now - _pullWalkTickAt > Ms(PullPausedMs))
            {
                _pullWalkSince = _pullWalkStarted = now;
                _pullClosest = double.MaxValue;
            }
            _pullWalkTickAt = now;
            if (member.Distance < _pullClosest - PullProgress)
            {
                _pullClosest = member.Distance;
                _pullWalkSince = now;     // getting there: the clock starts again
            }
            if (_pullWalkSince != Never && (now - _pullWalkSince > Ms(PullWalkMs) ||
                                            _pullWalkStarted != Never && now - _pullWalkStarted > Ms(PullWalkMaxMs)))
            {
                // Mobs on us: they stand in the way, not a wall. These are fought first; the group is no worse for it
                // (before, its place was left for minutes, and the walk went on to the next one with them in tow).
                string how = $" ({member.Distance / 100:0} m kalmıştı, {(now - _pullWalkStarted).TotalSeconds:0} sn yüründü" +
                             (state.Walking == false ? ", önü kapalıydı" : "") + $", peşte {chasing} mob)";
                if (state.Targets.Any(t => t.AttacksMe && t.Distance <= t.Reach * 1.4))
                {
                    DropPull(now);
                    return EndPull(actions, $"Gruba giderken moblar yolu kapattı; önce onlar kesiliyor.{how}");
                }
                // Can't get to it (seen in the game: 30 s walking along a wall): leave it.
                _walkGoal = member.Position;
                StuckHere(state);
                _pulled[group.Key] = now;
                _pulledQuiet.Add(group.Key);
                // Not again in a minute (recorded on c3: 30 give-ups in 22 min, the same groups
                // tried again and again): its mobs are left for 5 minutes unless they come to us.
                foreach (var t in group)
                    _unreachable[t.Id] = now + Ms(PullUnreachableMs);
                GaveUpAt(state, member.Position);
                _pullGroup = 0;
                _pullHitSince = _pullWalkSince = _pullWalkStarted = Never;
                actions.Add(new NoteAction($"Gruba ulaşılamadı; bırakıldı.{how}"));
                return true;
            }
            _walkGoal = member.Position;
            SetAttack(false, p, actions, refresh);
            // To the group, around the others (they'd come too early, from the wrong side).
            int pulling = group.Key;
            SetMoves(Around(state, dx, dy, radius * 0.5, p, m => m.Group == pulling, member.Position), p, actions, refresh);
            Did("Mob grubu toplanıyor");
            if (Phase != BotPhase.Moving)
                Enter(BotPhase.Moving, now);
            _movingSince = Never;
            CheckBlocked(state, p, actions, mobClose: member.Distance <= member.Reach * 2);
        }
        return true;
    }

    /// <summary>The next group: the one the shortest round of those left starts with, setting out the way we are going
    /// (always the nearest: in, hit, and back again past where we came from).</summary>
    private IGrouping<int, TargetInfo> NextOfRound(GameState state, BotProfile p, List<IGrouping<int, TargetInfo>> fresh)
    {
        var near = fresh.OrderBy(g => g.Min(t => t.Distance)).Take(TourMost).ToList();
        if (near.Count < 2 || state.Position is not Memory.Vec3 me || near.Any(g => Centre(g) == null))
            return near[0];
        return near[TourStart(me, [.. near.Select(g => g.MinBy(t => t.Distance)!.Position ?? Centre(g)!.Value)], Heading(state, p))];
    }

    /// <summary>Gathering is over (or not needed): the normal fight takes it from here.</summary>
    private bool EndPull(List<BotAction> actions, string? note)
    {
        if (_pulling && note != null)
            actions.Add(new NoteAction(note));
        if (_pulling && _gatherFrom != Never)
        {
            _gathers++;
            _gatherSec += (_gatherSeen - _gatherFrom).TotalSeconds;
            _gatherMobs += _gatherChasing;
        }
        _gatherFrom = Never;
        _pulling = false;
        _pullGroup = 0;
        _pullHitSince = Never;
        _pullAnchor = null;
        return false;
    }
}
