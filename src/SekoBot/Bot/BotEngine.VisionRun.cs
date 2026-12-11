using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: the items picked up and thrown this run (and the yang won) kept on disk for each character, so that
/// PARDUS restarting for an update goes on with them (the user: "En çok toplananlarda sadece 2 item gözüküyor" — the
/// list began again after each update). A count saved within <see cref="VisionExpMeter.GoOnWithin"/> is gone on with,
/// as the EXP count is.
/// </summary>
internal sealed partial class BotEngine
{
    internal sealed class KeptRun
    {
        public DateTime At { get; set; }
        public long Yang { get; set; }
        public Dictionary<string, int> Picked { get; set; } = [];
        public Dictionary<string, int> Thrown { get; set; } = [];
        /// <summary>How long the bot had run, and its mobs and deaths: the panel's time and counts go on after an update
        /// as its EXP, items and yang do (the time started from 0 again, "9 dk" by EXP gained in 25).</summary>
        public double Minutes { get; set; }
        public int Kills { get; set; }
        public int Deaths { get; set; }
    }

    private static string RunFile => Path.Combine(Config.ProfileStore.Directory, "gorunum-oturum.json");
    private string? _runRestoredFor;
    /// <summary>The count kept on disk may be gone on with (a restart of its own, or PARDUS just opened by an update).</summary>
    private bool _runMayRestore;

    /// <summary>The next start is a restart of its own (an update, back in the game after a break or a disconnect): the
    /// counts kept on disk are gone on with. Set by the UI right before such a start; a start by the user begins from 0.</summary>
    public bool GoOnFromDisk { get; set; }

    /// <summary>A new run (the counts already emptied): whether the one kept on disk is gone on with.</summary>
    private void FreshRun(bool fromDisk)
    {
        _runMayRestore = fromDisk;
        _runRestoredFor = null;
        _runSaved = (-1, -1, -1, -1, -1);
    }
    private TimeSpan _runSavedAt = TimeSpan.FromDays(-1);
    private (long Yang, int Picked, int Thrown, int Kills, int Deaths) _runSaved = (-1, -1, -1, -1, -1);
    private TimeSpan _runWrittenAt = TimeSpan.FromDays(-1);
    private static readonly TimeSpan RunSaveEvery = TimeSpan.FromSeconds(30);

    /// <summary>The character's name as the character window gave it (empty: not read yet).</summary>
    private string VisionName => _sheet?.Name ?? "";

    /// <summary>Once the name is known: the count kept before a restart added back; then saved when it changes.</summary>
    private void KeepRunTick(TimeSpan now)
    {
        string name = VisionName;
        if (name.Length == 0)
            return;
        string key = Config.CharacterSettings.Fold(name);
        if (_runRestoredFor != key)
        {
            _runRestoredFor = key;
            var all = SharedFile.Update<Dictionary<string, KeptRun>>(RunFile, _ => { });
            if (_runMayRestore && all?.GetValueOrDefault(key) is { } kept && DateTime.Now - kept.At is var gap && gap >= TimeSpan.Zero && gap <= VisionExpMeter.GoOnWithin)
            {
                lock (_chatGate)
                {
                    _chat.Restore(kept.Yang, kept.Picked);
                    foreach (var (item, count) in kept.Thrown)
                        _thrownNow[item] = _thrownNow.GetValueOrDefault(item) + count;
                }
                if (kept.Minutes > 0)
                {
                    _botStarted -= TimeSpan.FromMinutes(kept.Minutes);
                    // The summary's time too: "14 dk · 76.304 EXP" was written, the EXP of the whole run, the time since the update.
                    _sessionStartedAt -= TimeSpan.FromMinutes(kept.Minutes);
                }
                _visionBrain?.AddCounts(kept.Kills, kept.Deaths);
                if (kept.Picked.Count > 0)
                    _log($"🎒 Güncellemeden önce toplanan eşyalar sayıma eklendi ({kept.Picked.Values.Sum()} eşya, {kept.Picked.Count} çeşit).");
            }
            _runSavedAt = now;
            return;
        }
        if (now - _runSavedAt < RunSaveEvery)
            return;
        _runSavedAt = now;
        KeptRun run;
        lock (_chatGate)
        {
            var count = (_chat.Yang, _chat.ItemCount, _thrownNow.Values.Sum(), VisionKills, VisionDeaths);
            // Unchanged: the time written again each minute only (a quiet spell before an update still goes on).
            if (count == _runSaved && now - _runWrittenAt < TimeSpan.FromMinutes(1))
                return;
            _runWrittenAt = now;
            _runSaved = count;
            run = new KeptRun
            {
                At = DateTime.Now,
                Yang = _chat.Yang,
                Picked = new(_chat.Items, StringComparer.OrdinalIgnoreCase),
                Thrown = new(_thrownNow, StringComparer.CurrentCultureIgnoreCase),
                Minutes = Math.Max(0, (now - _botStarted).TotalMinutes),
                Kills = VisionKills,
                Deaths = VisionDeaths,
            };
        }
        Background.Forget(Task.Run(() => SharedFile.Update<Dictionary<string, KeptRun>>(RunFile, all => all[key] = run)), "Oturum eşya kaydı");
    }
}
