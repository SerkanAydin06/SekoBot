using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// The EXP earned, from the character window read once a minute (C): what came since the last look, on average an
/// hour, and how long till the next level. A level gained between two looks is counted right: what was still needed
/// for it, plus the new level's EXP so far. A misread (the level's whole EXP changing within a level, a jump of
/// several levels, the EXP going down) is not counted: the next look is compared with that one.
/// </summary>
internal sealed class VisionExpMeter(Func<string, VisionExpMeter.Kept?>? load = null, Action<VisionExpMeter.Kept>? keep = null)
{
    /// <summary>The count kept on disk (PARDUS restarted for an update goes on with it, not from 0).</summary>
    internal sealed class Kept
    {
        public string Name { get; set; } = "";
        public int Level { get; set; }
        public long Exp { get; set; }
        public long Needed { get; set; }
        public DateTime FirstAt { get; set; }
        public DateTime LastAt { get; set; }
        public long Gained { get; set; }
        public int Levels { get; set; }
    }

    /// <summary>A kept count this fresh is gone on with (an update's restart takes a minute or two).</summary>
    internal static readonly TimeSpan GoOnWithin = TimeSpan.FromMinutes(20);

    private readonly object _gate = new();
    private CharacterSheet? _last;
    private DateTime _firstAt, _lastAt;
    private long _gained;
    private int _levels;

    /// <summary>What one look added (null: the first look, or not counted).</summary>
    public readonly record struct Step(long Gained, bool LevelUp);

    /// <summary>The count kept on disk not gone on with (the bot started by the user: a new run from 0).</summary>
    private bool _fresh;

    /// <param name="goOnFromDisk">A restart of its own (an update, back in the game): the count kept on disk gone on
    /// with; started by the user: from 0 (the user: "her durdurup başlattığımızda oturum bilgileri de sıfırlansın").</param>
    public void Reset(bool goOnFromDisk = true)
    {
        lock (_gate)
        {
            _fresh = !goOnFromDisk;
            _last = null;
            _gained = 0;
            _levels = 0;
        }
    }

    public Step? Add(CharacterSheet sheet, DateTime at)
    {
        lock (_gate)
        {
            if (sheet.Level <= 0 || sheet.Exp < 0 || sheet.Needed < 0)
                return null;
            if (_last == null && !_fresh && load?.Invoke(sheet.Name) is { } kept && at - kept.LastAt is var gap
                && gap >= TimeSpan.Zero && gap <= GoOnWithin && kept.Level > 0)
                (_last, _firstAt, _lastAt, _gained, _levels) =
                    (new CharacterSheet(kept.Name, kept.Level, kept.Exp, kept.Needed), kept.FirstAt, kept.LastAt, kept.Gained, kept.Levels);
            if (_last is not { } was || Config.CharacterSettings.Fold(sheet.Name) != Config.CharacterSettings.Fold(was.Name))
            {
                (_last, _firstAt, _lastAt, _gained, _levels) = (sheet, at, at, 0, 0);
                Keep();
                return null;
            }
            long gain;
            bool up = false;
            if (sheet.Level == was.Level)
            {
                // The level's whole EXP is the same in every look (seen 318.844 + 187.046 = 365.591 + 140.299).
                long total = was.Exp + was.Needed, now = sheet.Exp + sheet.Needed;
                if (total > 0 && Math.Abs(now - total) > total / 100)
                    return null; // misread: kept the last good one
                gain = sheet.Exp - was.Exp;
                if (gain < 0)
                {
                    // Down (died: a penalty) or misread: not counted, compared from here on.
                    (_last, _lastAt) = (sheet, at);
                    return null;
                }
            }
            else if (sheet.Level == was.Level + 1)
            {
                gain = was.Needed + sheet.Exp;
                up = true;
                _levels++;
            }
            else
            {
                // Several levels at once or a misread level: not counted.
                (_last, _lastAt) = (sheet, at);
                return null;
            }
            _gained += gain;
            (_last, _lastAt) = (sheet, at);
            Keep();
            return new Step(gain, up);
        }
    }

    private void Keep()
    {
        if (keep != null && _last is { } s)
            keep(new Kept { Name = s.Name, Level = s.Level, Exp = s.Exp, Needed = s.Needed, FirstAt = _firstAt, LastAt = _lastAt, Gained = _gained, Levels = _levels });
    }

    /// <summary>EXP earned since the first look.</summary>
    public long Gained { get { lock (_gate) return _gained; } }
    public int LevelsGained { get { lock (_gate) return _levels; } }
    public CharacterSheet? Last { get { lock (_gate) return _last; } }

    /// <summary>On average an hour (null: under two minutes looked at).</summary>
    public double? PerHour
    {
        get
        {
            lock (_gate)
            {
                var span = _lastAt - _firstAt;
                return _last == null || span < TimeSpan.FromMinutes(2) ? null : _gained / span.TotalHours;
            }
        }
    }

    /// <summary>How long till the next level at this pace (null: not known).</summary>
    public TimeSpan? ToLevel => PerHour is double rate && rate > 0 && Last is { } s ? TimeSpan.FromHours(s.Needed / rate) : null;

    public static string Span(TimeSpan t) =>
        t.TotalMinutes < 1 ? "1 dk'dan az" : t.TotalHours < 1 ? $"{t.TotalMinutes:0} dk" : t.TotalHours < 48 ? $"{(int)t.TotalHours} sa {t.Minutes} dk" : $"{t.TotalDays:0} gün";
}
