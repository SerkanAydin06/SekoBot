using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// BELLEK mode: the run's counts (time, EXP, mobs, yang, potions, deaths, items) kept on disk for each character, so that
/// PARDUS restarting by itself (an update, back in the game) goes on with them (the user, 2026-12-21: after each update the
/// night's EXP began from 0). A start by the user begins from 0, as in GÖRÜNTÜ (<see cref="KeptRun"/>).
/// </summary>
internal sealed partial class BotEngine
{
    internal sealed class KeptMemoryRun
    {
        public DateTime At { get; set; }
        public double Minutes { get; set; }
        public int Kills { get; set; }
        public long Exp { get; set; }
        public int Levels { get; set; }
        public long Yang { get; set; }
        public int HpPotions { get; set; }
        public int MpPotions { get; set; }
        public int Deaths { get; set; }
        /// <summary>Minutes farmed since the last break out of the game.</summary>
        public double Played { get; set; }
        /// <summary>Item number → picked, thrown, sold.</summary>
        public Dictionary<int, int[]> Items { get; set; } = [];
    }

    private static string MemoryRunFile => Path.Combine(Config.ProfileStore.Directory, "bellek-oturum.json");
    private readonly RunKeeper _memRuns = new(MemoryRunFile);
    private bool _memRunMayRestore;
    private string? _memRunFor;
    private TimeSpan _memRunSavedAt = TimeSpan.FromDays(-1);

    /// <summary>Farmed since the last break out of the game (told by the window, kept with the counts).</summary>
    public TimeSpan PlayedSinceBreak { get; set; }
    private TimeSpan? _keptPlayed;

    /// <summary>What was farmed before PARDUS restarted itself; given once.</summary>
    public TimeSpan? TakeKeptPlayed()
    {
        var kept = _keptPlayed;
        _keptPlayed = null;
        return kept;
    }

    /// <summary>
    /// The time to the next break goes on after an update (2026-12-24: each update began the 120 minutes again, the break
    /// never came). A time already at the break belongs to one taken: not gone on with.
    /// </summary>
    internal static TimeSpan GoOnPlayed(TimeSpan kept, int playMinutes) =>
        kept > TimeSpan.Zero && kept < TimeSpan.FromMinutes(Math.Max(1, playMinutes) - 1) ? kept : TimeSpan.Zero;

    /// <summary>A new run in BELLEK mode (counts emptied): whether the one kept on disk is gone on with.</summary>
    private void FreshMemoryRun(bool fromDisk)
    {
        _memRunMayRestore = fromDisk;
        _memRunFor = null;
    }

    /// <summary>Once the character's name is known: the counts kept before a restart added back; then saved every 30 s.</summary>
    private void KeepMemoryRunTick(WorldSnapshot world, TimeSpan now)
    {
        if (_world is not { } reader || reader.CharacterName is not { Length: > 0 } name)
            return;
        string key = Config.CharacterSettings.Fold(name);
        if (_memRunFor != key)
        {
            _memRunFor = key;
            _memRunSavedAt = now;
            var all = SharedFile.Update<Dictionary<string, KeptMemoryRun>>(MemoryRunFile, _ => { });
            if (_memRunMayRestore && all?.GetValueOrDefault(key) is { } kept && GoesOn(kept.At, DateTime.Now, TimeSpan.FromMinutes(Profile.LogoutRestMin)))
            {
                var took = TimeSpan.FromMinutes(Math.Max(0, kept.Minutes));
                _botStarted -= took;
                _sessionStartedAt -= took;
                _session.Restore(kept.Kills, kept.Exp, kept.Levels, kept.Yang, kept.HpPotions, kept.MpPotions, took);
                _brain.AddDeaths(kept.Deaths);
                _keptPlayed = TimeSpan.FromMinutes(Math.Max(0, kept.Played));
                foreach (var (vnum, c) in kept.Items)
                    if (c.Length == 3)
                        _sessionItems.Restore(vnum, c[0], c[1], c[2]);
                _log($"📊 Güncellemeden önceki sayımlar sürüyor: {took.TotalMinutes:0} dk, {kept.Exp:N0} EXP, {kept.Kills} mob, {kept.Deaths} ölüm.");
            }
            _memRunMayRestore = false;
            return;
        }
        if (now - _memRunSavedAt < RunSaveEvery)
            return;
        _memRunSavedAt = now;
        _memRuns.Later(key, MemoryRunNow(world, now));
    }

    /// <summary>The bot stops: what was counted since the last save isn't lost (2027-01-02: 436 mobs before an update, 426 after
    /// it; every second restart lost up to 13). Nothing before the character was known: the counts kept would be emptied.</summary>
    private void KeepMemoryRunAtStop()
    {
        if (_memRunFor is { } key && _sessionStarted && !Profile.ScreenPlay)
            _memRuns.AtOnce(key, MemoryRunNow(World, _clock.Elapsed));
    }

    private KeptMemoryRun MemoryRunNow(WorldSnapshot? world, TimeSpan now)
    {
        var report = _session.Report(world, now);
        return new KeptMemoryRun
        {
            At = DateTime.Now,
            Minutes = Math.Max(0, (now - _botStarted).TotalMinutes),
            Kills = report.Kills,
            Exp = report.Exp,
            Levels = report.LevelsGained,
            Yang = report.Yang,
            HpPotions = report.HpPotionsUsed,
            MpPotions = report.MpPotionsUsed,
            Deaths = _brain.Deaths,
            Played = PlayedSinceBreak.TotalMinutes,
            Items = _sessionItems.Rows().ToDictionary(r => r.Vnum, r => new[] { r.Picked, r.Thrown, r.Sold }),
        };
    }

    /// <summary>A count saved this recently is gone on with (as in GÖRÜNTÜ); a break out of the game may lie between.</summary>
    internal static bool GoesOn(DateTime savedAt, DateTime now, TimeSpan rest = default) => now - savedAt is var gap && gap >= TimeSpan.Zero && gap <= VisionExpMeter.GoOnWithin + rest;
}
