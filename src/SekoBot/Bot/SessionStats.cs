using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>What the bot achieved since it was started, measured in the game's memory.</summary>
/// <param name="ExpPercent">How far into the current level (0..100), or null.</param>
/// <param name="ToLevel">Estimated time until the next level at the current pace, or null.</param>
/// <param name="HpPotionsLeft">HP potions (the item on the HP potion key) left in the inventory, or null.</param>
internal sealed record SessionReport(int Kills, long Exp, int LevelsGained, long Yang, int Level, double? ExpPercent,
    TimeSpan? ToLevel, int HpPotionsUsed, int MpPotionsUsed, int? HpPotionsLeft, int? MpPotionsLeft);

/// <summary>
/// Counts kills, experience, money and potions from memory snapshots.
/// <para>
/// A kill is a mob that was alive within <see cref="KillRangeMetres"/> of the character and then
/// died (or vanished), with the character's experience going up within a few seconds of it. Mobs
/// killed by other players nearby don't give us experience, so they aren't counted.
/// </para>
/// </summary>
internal sealed class SessionStats
{
    public const double KillRangeMetres = 8;
    private static readonly TimeSpan NearMemory = TimeSpan.FromSeconds(3), ExpWindow = TimeSpan.FromSeconds(4);

    private readonly Dictionary<int, TimeSpan> _near = [];      // mob id → last seen alive near us
    private readonly Dictionary<int, TimeSpan> _died = [];      // mob id → when it died near us (waiting for exp)
    private readonly Dictionary<int, TimeSpan> _counted = [];   // already counted (ids get reused much later)
    private HashSet<int> _previousNear = [];
    private TimeSpan _lastExpUp = TimeSpan.FromDays(-1), _started;
    private long? _exp, _needExp, _yang;
    private int _level;
    /// <summary>Since when the experience reads lower than before with the level the same (a level up in the middle).</summary>
    private TimeSpan _lowSince = TimeSpan.MinValue;
    /// <summary>A level up taken from the experience alone (the level read lagging): not counted again when it comes.</summary>
    private bool _levelTaken;
    /// <summary>The experience low this long with the level unchanged: the level up is taken as done (seen 2026-11-27:
    /// the level read stayed old for 20 minutes, nothing was counted, the bot stopped for "no EXP" among 17 mobs).</summary>
    internal static readonly TimeSpan LevelLag = TimeSpan.FromSeconds(8);
    /// <summary>Since when the level reads higher with the experience not started anew yet.</summary>
    private TimeSpan _levelFirst = TimeSpan.MinValue;
    private int? _hpLeft, _mpLeft;

    public int Kills { get; private set; }
    public long Exp { get; private set; }
    public int LevelsGained { get; private set; }
    public long Yang { get; private set; }
    public int HpPotionsUsed { get; private set; }
    public int MpPotionsUsed { get; private set; }

    /// <summary>Raised once when the potions of a kind run out ("HP" or "MP").</summary>
    public event Action<string>? PotionsRanOut;

    public void Reset(TimeSpan now)
    {
        _near.Clear();
        _died.Clear();
        _counted.Clear();
        _previousNear = [];
        _lastExpUp = TimeSpan.FromDays(-1);
        _exp = _needExp = _yang = null;
        _hpLeft = _mpLeft = null;
        _level = 0;
        _lowSince = _levelFirst = TimeSpan.MinValue;
        _levelTaken = false;
        _started = now;
        Kills = LevelsGained = HpPotionsUsed = MpPotionsUsed = 0;
        Exp = Yang = 0;
    }

    /// <summary>The counts of the run before a restart (an update) added back; <paramref name="took"/> the time it had run
    /// (the rates count it too).</summary>
    public void Restore(int kills, long exp, int levels, long yang, int hpPotions, int mpPotions, TimeSpan took)
    {
        Kills += Math.Max(0, kills);
        Exp += Math.Max(0, exp);
        LevelsGained += Math.Max(0, levels);
        Yang += Math.Max(0, yang);
        HpPotionsUsed += Math.Max(0, hpPotions);
        MpPotionsUsed += Math.Max(0, mpPotions);
        _started -= took;
    }

    /// <summary>The run goes on after <paramref name="away"/> (a break, kicked): the counts kept, the time away not counted
    /// (for the rates), the game's numbers read anew (the login screen reads nothing).</summary>
    public void GoOn(TimeSpan away)
    {
        _near.Clear();
        _died.Clear();
        _previousNear = [];
        _exp = _needExp = _yang = null;
        _hpLeft = _mpLeft = null;
        _level = 0;
        _lowSince = _levelFirst = TimeSpan.MinValue;
        _levelTaken = false;
        _started += away;
        _lastExpUp += away;
    }

    /// <param name="hpPotion">The item number of the HP potion (on its quick slot key), if known.</param>
    public void Update(WorldSnapshot world, TimeSpan now, int? hpPotion, int? mpPotion)
    {
        bool expUp = TrackProgress(world, now, hpPotion, mpPotion);
        TrackKills(world, now, expUp);
    }

    /// <returns>True when the experience went up just now.</returns>
    private bool TrackProgress(WorldSnapshot world, TimeSpan now, int? hpPotion, int? mpPotion)
    {
        if (world.Progress is not { } progress)
            return false;
        bool expUp = false;
        if (_exp is long exp && _needExp is long need)
        {
            if (world.Level > _level && _level > 0 && !_levelTaken && progress.Exp >= exp && exp > 0)
            {
                // The level was raised a moment before the experience starts anew: the old level's whole experience would be
                // counted once more (2026-12-20: 4.4 Mn too many at level 27). Waited for a little.
                if (_levelFirst == TimeSpan.MinValue)
                    _levelFirst = now;
                if (now - _levelFirst < LevelLag)
                    return false;
            }
            _levelFirst = TimeSpan.MinValue;
            if (world.Level > _level && _level > 0 && _levelTaken)
            {
                // The level read caught up with a level up already counted.
                if (progress.Exp > exp)
                    Exp += progress.Exp - exp;
                LevelsGained += world.Level - _level - 1;
                _levelTaken = false;
                expUp = progress.Exp > exp;
            }
            else if (world.Level > _level && _level > 0)
            {
                // Level up: the rest of the old level, plus what is already in the new one.
                Exp += need + progress.Exp;
                LevelsGained += world.Level - _level;
                expUp = true;
            }
            else if (world.Level == _level && progress.Exp > exp)
            {
                Exp += progress.Exp - exp;
                expUp = true;
            }
            else if (world.Level == _level && progress.Exp < exp && Lost(exp, need, progress))
            {
                // Died: nothing gained; counted on from here (below).
            }
            else if (world.Level == _level && progress.Exp < exp && _lowSince != TimeSpan.MinValue && now - _lowSince >= LevelLag)
            {
                // Low for long and the level still the old one: the level up is done, only its read lags.
                Exp += need + progress.Exp; // the rest of the old level ("left to the level" before), plus the new one
                LevelsGained++;
                _levelTaken = true;
                expUp = true;
            }
            else if (world.Level == _level && progress.Exp < exp)
            {
                if (_lowSince == TimeSpan.MinValue)
                    _lowSince = now;
                // The experience back near 0 with the level not raised yet: the game is in the middle of a level up
                // (it resets the experience a moment before the level). Not kept — else the "left to the level" read
                // now (nearly a whole new level) was counted at the level up (seen: 10 Mn EXP per hour shown).
                if (_yang is long y0 && progress.Yang > y0)
                    Yang += progress.Yang - y0;
                _yang = progress.Yang;
                return false;
            }
        }
        if (_yang is long yang && progress.Yang > yang)
            Yang += progress.Yang - yang;
        _lowSince = TimeSpan.MinValue;
        // "Left to the level" only gets smaller within a level. More of it all at once: the game set the new level's need
        // a moment before the experience and the level (2026-12-20: 2.6 Mn EXP too many counted at a level up).
        _needExp = world.Level == _level && _exp is long was && _needExp is long left && progress.Exp >= was && progress.NeedExp > left
            ? Math.Max(0, left - (progress.Exp - was)) : progress.NeedExp;
        _exp = progress.Exp;
        _yang = progress.Yang;
        _level = world.Level;
        if (expUp)
            _lastExpUp = now;

        _hpLeft = Potions(progress, hpPotion, _hpLeft, used => HpPotionsUsed += used, "HP");
        _mpLeft = Potions(progress, mpPotion, _mpLeft, used => MpPotionsUsed += used, "MP");
        return expUp;
    }

    /// <summary>
    /// The experience is lower because the character died, not because a new level began: the level is as long as before
    /// (what is there plus what is left) and was far from full, or most of the experience is still there (a new level starts near 0). Taken for
    /// a level up, the whole rest of the level was counted as gained (2026-12-20: 3 Mn too many after two deaths).
    /// </summary>
    private static bool Lost(long exp, long need, CharacterProgress progress) =>
        Math.Abs(progress.Exp + progress.NeedExp - (exp + need)) <= (exp + need) / 1000 && need > (exp + need) / 10 || progress.Exp >= exp / 2 && progress.Exp > 0;

    private int? Potions(CharacterProgress progress, int? vnum, int? before, Action<int> used, string kind)
    {
        if (progress.Inventory.Count == 0)
            return before; // the bag not read (going to the login screen): no count
        if (vnum is not int item)
            return before == null ? null : 0; // the quick slot became empty: none left
        int left = progress.Count(item);
        if (before is int had && left < had)
            used(had - left);
        if (left == 0 && before is > 0)
            PotionsRanOut?.Invoke(kind);
        return left;
    }

    private void TrackKills(WorldSnapshot world, TimeSpan now, bool expUp)
    {
        double range = KillRangeMetres * 100;
        var alive = new HashSet<int>();
        var nearNow = new HashSet<int>();
        foreach (var mob in world.Mobs)
        {
            alive.Add(mob.Id);
            if (mob.Position.DistanceXY(world.Player) <= range)
            {
                _near[mob.Id] = now;
                nearNow.Add(mob.Id);
            }
        }
        // Died: shown dead, or gone from the world, after being alive near us.
        foreach (var dead in world.DeadMobs ?? [])
            MarkDied(dead.Id, now);
        foreach (int id in _previousNear)
            if (!alive.Contains(id))
                MarkDied(id, now);
        _previousNear = nearNow;

        if (expUp)
        {
            foreach (var (id, when) in _died.ToList())
            {
                if (now - when > ExpWindow)
                    continue;
                Kills++;
                _counted[id] = now;
                _died.Remove(id);
            }
        }
        foreach (var (id, when) in _died.ToList())
            if (now - when > ExpWindow)
                _died.Remove(id); // no experience came: killed by someone else
        foreach (var (id, when) in _near.ToList())
            if (now - when > TimeSpan.FromSeconds(30))
                _near.Remove(id);
        foreach (var (id, when) in _counted.ToList())
            if (now - when > TimeSpan.FromMinutes(2))
                _counted.Remove(id);
    }

    private void MarkDied(int id, TimeSpan now)
    {
        if (_counted.ContainsKey(id) || _died.ContainsKey(id))
            return;
        if (_near.TryGetValue(id, out var seen) && now - seen <= NearMemory)
        {
            // Experience that came just before the death was noticed counts too.
            if (now - _lastExpUp <= TimeSpan.FromSeconds(1.5))
            {
                Kills++;
                _counted[id] = now;
                return;
            }
            _died[id] = now;
        }
    }

    public SessionReport Report(WorldSnapshot? world, TimeSpan now)
    {
        double? percent = null;
        TimeSpan? toLevel = null;
        if (world?.Progress is { } progress && progress.Exp + progress.NeedExp > 0)
        {
            percent = 100.0 * progress.Exp / (progress.Exp + progress.NeedExp);
            var running = now - _started;
            if (Exp > 0 && running >= TimeSpan.FromMinutes(1))
                toLevel = TimeSpan.FromHours(progress.NeedExp / (Exp / running.TotalHours));
        }
        return new SessionReport(Kills, Exp, LevelsGained, Yang, world?.Level ?? _level, percent, toLevel,
            HpPotionsUsed, MpPotionsUsed, _hpLeft, _mpLeft);
    }
}
