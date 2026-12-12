using SekoBot.Config;

namespace SekoBot.Bot;

/// <summary>
/// Groups (Grupları topla on): the mobs are touched one by one (walked to, hit a moment) so they follow the character;
/// once enough are round it (or none left near, or the HP drops), all are hit together with the attack skills. How
/// many is learned: a fight the HP stayed high in, two more next time; one it dropped low in, one fewer.
/// </summary>
internal sealed partial class VisionBrain
{
    internal enum PullState { Off, Pulling, Fighting }

    private PullState _pull;
    /// <summary>Set by the engine when a trip or the bag is due: no new group gathered (what hits is fought).</summary>
    public bool HoldPull { get; set; }
    /// <summary>Holding (<see cref="HoldPull"/>): nothing hitting, standing — the engine may start what it waits for.</summary>
    public bool Waiting { get; private set; }
    private TimeSpan _pullSince;
    private TimeSpan? _calmSince;
    private int _touched, _fightMost;
    /// <summary>Where mobs were touched lately (not gone to again while gathering; fought after).</summary>
    private readonly List<(Point Spot, TimeSpan Until)> _touchedMobs = [];
    private double _fightLow = 1;
    /// <summary>How many to gather now (learned; at most the setting).</summary>
    private int _pullWant;
    internal PullState Pulling => _pull;
    internal int PullWant => _pullWant;

    /// <summary>Mobs this near the character's feet (of the height) are with it (following, fighting).</summary>
    internal const double NearRing = 0.12;
    /// <summary>Only mobs this near (of the height) are gone to for the group; none left: the group is fought.</summary>
    internal const double PullReach = 1.0; // every mob on screen (the user: "çevrede ne kadar mob görürse hemen toplayıp kesecek")
    /// <summary>A mob is hit this long to have it follow (one swing; 0,7 s till 2026-12-11, the user: "hızlı, tak tak tak").</summary>
    internal static readonly TimeSpan TouchTime = TimeSpan.FromMilliseconds(350);
    /// <summary>Gathering at most this long.</summary>
    internal static readonly TimeSpan PullMost = TimeSpan.FromSeconds(25);
    /// <summary>The HP this low while gathering: fought at once.</summary>
    internal const double PullStopHp = 0.6;
    /// <summary>How many to gather at first.</summary>
    internal const int PullFirst = 5;

    /// <summary>After a death: no more than this gathered till <see cref="_pullCeilingUntil"/>.</summary>
    private int _pullCeiling = int.MaxValue;
    private TimeSpan _pullCeilingUntil;
    internal static readonly TimeSpan PullCeilingFor = TimeSpan.FromMinutes(90);

    /// <summary>No gathering till then (after dying, after a mob too strong).</summary>
    private TimeSpan _noPullUntil;

    /// <summary>Died: fewer gathered from now on, none for a while.</summary>
    private void PullAfterDeath(TimeSpan now, List<BotAction> actions)
    {
        if (!profile().PullGroups)
            return;
        int was = _pullWant;
        _pullWant = Math.Max(2, _pullWant - 2);
        _pull = PullState.Off;
        _noPullUntil = now + TimeSpan.FromMinutes(2);
        // Not grown back to as many for a while (seen: died with 13, back to 13 in 40 minutes, died again).
        _pullCeiling = _pullWant;
        _pullCeilingUntil = now + PullCeilingFor;
        actions.Add(new NoteAction($"🐺 Ölündüğü için mob toplama 2 dakika yapılmayacak; sonra {_pullWant} mob toplanacak (önce {was}); " +
                                   $"{PullCeilingFor.TotalMinutes:0} dakika bundan fazla toplanmayacak."));
    }

    /// <summary>Back from the seller: no group gathered till the HP is full, then a small one first (the user,
    /// 2026-12-12: 06:47 arrived into 24 mobs, gathered at once and died).</summary>
    private bool _arrivedWait;
    private TimeSpan? _arrivedAt;
    /// <summary>Waited for the HP at most this long after a trip.</summary>
    internal static readonly TimeSpan ArriveWaitMost = TimeSpan.FromSeconds(40);
    /// <summary>The HP counted full after a trip.</summary>
    internal const double ArriveHp = 0.95;

    /// <summary>Arrived back in the farm area from a trip.</summary>
    public void BackFromTrip()
    {
        _arrivedWait = true;
        _arrivedAt = null;
        _pull = PullState.Off;
        _pullWant = Math.Min(_pullWant, PullFirst);
    }

    /// <summary>Still waiting after a trip (true: no gathering yet); over once the HP is full.</summary>
    internal static bool WaitsAfterTrip(bool waiting, double hp, TimeSpan waited) =>
        waiting && hp < ArriveHp && waited < ArriveWaitMost;

    private bool HeldAfterTrip(double hp, TimeSpan now, List<BotAction> actions)
    {
        if (!_arrivedWait)
            return false;
        _arrivedAt ??= now;
        if (WaitsAfterTrip(true, hp, now - _arrivedAt.Value))
            return true;
        _arrivedWait = false;
        actions.Add(new NoteAction($"🐺 Yoldan sonra can doldu; mob toplanıyor (ilk grup {_pullWant} mob)."));
        return false;
    }

    private void ResetPull()
    {
        _noPullUntil = _pullCeilingUntil = TimeSpan.Zero;
        _arrivedWait = false;
        _pull = PullState.Off;
        _calmSince = null;
        _pullWant = Math.Min(PullFirst, Math.Max(2, profile().PullMaxMobs));
    }

    /// <summary>Mobs gone to for the group: farther than the ring round the character (any, before the first is
    /// touched), within reach, not left lately, in the farm area and not past a spot kept off — the same the walk goes to
    /// (it counted mobs it never went to: the bot stood gathering nothing till the time was up).</summary>
    private bool MoreToGather(VisionView view, Point me, int h, TimeSpan now, bool any = false) =>
        Gatherable(view, me, h, now, profile(), any).Any();

    private IEnumerable<Point> Gatherable(VisionView view, Point me, int h, TimeSpan now, BotProfile p, bool any, bool hit = false)
    {
        _touchedMobs.RemoveAll(t => t.Until <= now);
        return view.Mobs.Select(m => m.Body)
            .Where(b => Distance(b, me) is var d && (any || d > h * NearRing) && d <= h * PullReach
                        && !_triedMobs.Any(t => Distance(t.Spot, b) <= h * 0.05)
                        && !_touchedMobs.Any(t => Distance(t.Spot, b) <= h * 0.05)
                        && InArea(b, view, p) && !TowardsBad(b, view));
    }

    /// <summary>A group fought this long before the next is gathered while its last mob is still hit.</summary>
    internal static readonly TimeSpan RegatherAfter = TimeSpan.FromSeconds(1);
    private TimeSpan _fightSince;
    /// <summary>More gathered during a fight only with the HP at least this high (the potions drunk meanwhile).</summary>
    internal const double RegatherHp = 0.65;

    /// <summary>
    /// A mob hitting already (or one targeted) while more stand near: those hitting are part of the group, and the
    /// others are gathered too before all are hit (the user: "yanında moblar olduğu hâlde hâlâ toplu kesmiyor").
    /// Not with the HP low, nor when enough are round the character already. True: gathering started now.
    /// </summary>
    private bool GatherThoughHit(VisionView view, TimeSpan now, BotProfile p, double hp, bool hit, bool bar, List<BotAction> actions)
    {
        // Not before the start's steps are done (the windows, the buffs): what hits only fought back.
        if (_pull != PullState.Off || HoldPull || !(bar || hit) || !p.PullGroups || _revived != Revived.No || _returning || _trip != null || now < _noPullUntil
            || hp < PullStartHp || _start != StartStep.Done || OnMetin || HeldAfterTrip(hp, now, actions))
            return false;
        int h = view.State.Height;
        var me = Feet(view.State);
        int near = view.Mobs.Count(m => Distance(m.Body, me) <= h * NearRing);
        _pullWant = Math.Clamp(_pullWant, 2, Math.Max(2, p.PullMaxMobs));
        if (near >= _pullWant || !MoreToGather(view, me, h, now))
            return false;
        _pull = PullState.Pulling;
        _pullSince = now;
        _touched = Math.Max(1, near);
        _goal = null;
        _nearSince = null;
        actions.Add(new NoteAction(hit
            ? $"🐺 {Math.Max(1, near)} mob zaten vuruyor, yakında başkaları da var: onlar da toplanıyor (hedef {_pullWant} mob)."
            : $"🐺 Bir mob seçili, yakında başkaları da var: onlar da toplanıyor (hedef {_pullWant} mob)."));
        return true;
    }

    /// <summary>Gathering is started (while hit) only with the HP at least this high.</summary>
    internal const double PullStartHp = 0.75;

    /// <summary>The group's state this tick (true: gathering, the mobs not with the character yet gone to).</summary>
    private bool Pull(VisionView view, TimeSpan now, BotProfile p, double hp, bool hit, List<BotAction> actions)
    {
        if (!p.PullGroups || _revived != Revived.No || _returning || _trip != null || now < _noPullUntil || _start != StartStep.Done || OnMetin
            || _pull == PullState.Off && HeldAfterTrip(hp, now, actions))
        {
            _pull = PullState.Off;
            return false;
        }
        int h = view.State.Height;
        var me = Feet(view.State);
        int near = view.Mobs.Count(m => Distance(m.Body, me) <= h * NearRing);
        int cap = Math.Max(2, p.PullMaxMobs);
        if (now < _pullCeilingUntil)
            cap = Math.Max(2, Math.Min(cap, _pullCeiling));
        _pullWant = Math.Clamp(_pullWant, 2, cap);
        switch (_pull)
        {
            case PullState.Off:
                // Something hitting already (a bar, the HP going down): fought first.
                if (view.State.HasTarget || hit)
                {
                    StartFight(now, near);
                    return false;
                }
                // Only with a mob to go to (else it stood "gathering" nothing).
                if (HoldPull || !MoreToGather(view, me, h, now, any: true))
                    return false;
                _pull = PullState.Pulling;
                _pullSince = now;
                _touched = 0;
                actions.Add(new NoteAction($"🐺 Mob toplanıyor: birer kez vurup peşine takılmaları sağlanıyor (hedef {_pullWant} mob)."));
                break;
            case PullState.Pulling:
            {
                bool more = MoreToGather(view, me, h, now);
                string? why = near >= _pullWant ? $"{near} mob toplandı"
                    : hp < PullStopHp ? $"can %{hp * 100:0}'e düştü ({near} mob yanında)"
                    : now - _pullSince >= PullMost ? $"{PullMost.TotalSeconds:0} sn doldu ({near} mob yanında)"
                    : !more ? $"yakında başka mob yok ({near} mob yanında)"
                    : null;
                if (why == null)
                {
                    Enter(BotPhase.Gathering, now);
                    return true;
                }
                if (near == 0 && !view.State.HasTarget && !hit)
                {
                    // Nothing gathered, nothing hitting: no fight, looked for mobs as ever.
                    _pull = PullState.Off;
                    return false;
                }
                actions.Add(new NoteAction($"🐺 Toplama bitti: {why}; hepsine birden saldırılıyor."));
                StartFight(now, near);
                return false;
            }
            case PullState.Fighting:
                _fightLow = Math.Min(_fightLow, hp);
                _fightMost = Math.Max(_fightMost, near);
                // The group almost down (one left at most) and more mobs standing round: the next group gathered at
                // once (it went on with one or two at a time while many stood round: the user "sürekli toplayıp
                // toplayıp kesmesi lazım").
                // Fewer round it than wanted and more in the area: gathered meanwhile, never one or two fought while
                // many stand by (the user: "yanda 10 tane mob beklerken 1 tane mobu kesmekle uğraşıyor").
                if (near < _pullWant && now - _fightSince >= RegatherAfter && !HoldPull && hp >= RegatherHp && MoreToGather(view, me, h, now))
                {
                    GroupDone(actions, cap);
                    _pull = PullState.Pulling;
                    _pullSince = now;
                    _touched = Math.Max(1, near);
                    _goal = null;
                    _nearSince = null;
                    actions.Add(new NoteAction($"🐺 Grupta {near} mob kaldı, ekranda başka moblar var: onlar da toplanıyor (hedef {_pullWant} mob)."));
                    Enter(BotPhase.Gathering, now);
                    return true;
                }
                if (near > 0 || view.State.HasTarget)
                {
                    _calmSince = null;
                    return false;
                }
                _calmSince ??= now;
                if (now - _calmSince < TimeSpan.FromSeconds(1.5))
                    return false;
                GroupDone(actions, cap);
                _pull = PullState.Off;
                return false;
        }
        Enter(BotPhase.Gathering, now);
        return _pull == PullState.Pulling;
    }

    /// <summary>The group is done: how many next time by how the HP held.</summary>
    private void GroupDone(List<BotAction> actions, int cap)
    {
        int was = _pullWant;
        if (_fightLow < 0.35)
            _pullWant = Math.Max(2, _pullWant - 1);
        else if (_fightLow > 0.7 && _fightMost >= _pullWant - 1)
            _pullWant = Math.Min(cap, _pullWant + 2);
        if (_pullWant != was)
            actions.Add(new NoteAction($"🐺 Grup kesildi (en düşük can %{_fightLow * 100:0}); bundan sonra {_pullWant} mob toplanacak."));
    }

    private void StartFight(TimeSpan now, int near)
    {
        _fightSince = now;
        _touchedMobs.Clear();
        _pull = PullState.Fighting;
        _fightLow = 1;
        _fightMost = near;
        _calmSince = null;
        _goal = null;
        _nearSince = null;
    }

    /// <summary>Gathering, next to a mob: hit a moment, then on to the next (true: touched now).</summary>
    private bool Touched(Point at, TimeSpan now)
    {
        if (_nearSince is not { } since || now - since < TouchTime)
            return false;
        _touched++;
        // Not gone to again while gathering (it follows; those round the character aren't gone to anyway).
        _touchedMobs.Add((at, now + TimeSpan.FromSeconds(6)));
        _goal = null;
        _nearSince = null;
        return true;
    }
}
