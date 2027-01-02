using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using SekoBot.Config;

namespace SekoBot.Bot;

/// <summary>What one character earned in one hour.</summary>
internal sealed class GrowthHour
{
    /// <summary>The hour's start.</summary>
    public DateTime At { get; set; }
    /// <summary>Minutes farmed, and minutes spent on something else (market, fishing).</summary>
    public double Farm { get; set; }
    public double Other { get; set; }
    /// <summary>The part of <see cref="Other"/> spent fishing; the rest is the market (told apart since 2027-01-02: before that nobody fished).</summary>
    public double Fishing { get; set; }
    public int Kills { get; set; }
    public long Exp { get; set; }
    public long Yang { get; set; }
    public int Deaths { get; set; }
    public int Level { get; set; }
    /// <summary>The yang the character had, at the hour's last look.</summary>
    public long? Money { get; set; }
    /// <summary>Minutes by what they went on (<see cref="TimeUse.Names"/>); null: not told.</summary>
    public double[]? Use { get; set; }
    /// <summary>The EXP bonus the game showed (percent), on average over the hour's farming, and out of how many looks; null: not told.</summary>
    public double? Bonus { get; set; }
    public int BonusLooks { get; set; }
    /// <summary>Potions drunk: only in what is kept of the time before the hours (<see cref="Growth.Older"/>).</summary>
    public int Potions { get; set; }

    public void NoteBonus(int percent)
    {
        Bonus = ((Bonus ?? 0) * BonusLooks + percent) / (BonusLooks + 1);
        BonusLooks++;
    }
}

/// <summary>A bot's counters as last seen (they start again with every run).</summary>
internal sealed record GrowthMark(DateTime At, double Run, int Kills, long Exp, long Yang, int Deaths, int? Potions = null);

/// <summary>
/// The hours of one character, kept 90 days (after that a sum a month) beside its log on the computer that shows every bot (tum-gunlukler\NAME.gelisim.json):
/// the bots send only the counters of the run they are in, so what was added since the last look is put into the hours it was
/// earned in. The first time, the runs written in the character's logs are taken in as well.
/// </summary>
internal sealed partial class Growth
{
    public const string FileEnd = ".gelisim.json";
    internal const int KeepDays = 90;

    public List<GrowthHour> Hours { get; set; } = [];
    /// <summary>What was earned before the hours kept, a sum a month, its start as the hour: the report's "toplam" loses nothing.</summary>
    public List<GrowthHour> Older { get; set; } = [];
    public GrowthMark? Last { get; set; }
    /// <summary>The same by the place farmed at, a day at a time.</summary>
    public List<PlaceDay> Places { get; set; } = [];
    /// <summary>The run before a restart: PARDUS shows 0 for a moment, then goes on with that run's numbers.</summary>
    public GrowthMark? Before { get; set; }
    /// <summary>The bot's minutes by what they went on, as last told (they start again with its PARDUS).</summary>
    public double[]? LastUse { get; set; }

    /// <summary>What was added to the minutes since the last look goes into the hour <paramref name="now"/> is in.</summary>
    internal void NoteUse(double[] use, DateTime now)
    {
        if (use.Length != TimeUse.Names.Length)
            return;
        bool on = LastUse is { } l && l.Length == use.Length && use.Zip(l).All(v => v.First >= v.Second - 0.01);
        double[] added = on ? [.. use.Zip(LastUse!, (a, b) => Math.Max(0, a - b))] : use;
        LastUse = use;
        if (added.Sum() < 0.005)
            return;
        var hour = Of(HourOf(now));
        hour.Use = hour.Use is { } u && u.Length == added.Length ? [.. u.Zip(added, (a, b) => a + b)] : added;
    }

    /// <summary>The counters now; <paramref name="farming"/>: the time counts as farming.</summary>
    public void Note(GrowthMark now, bool farming, int level, PlaceNote? place = null, bool fishing = false)
    {
        if (Last is not { } last)
        {
            // The first look: the run so far was earned over its own length.
            Add(now.Kills, now.Exp, now.Yang, now.Deaths, now.Run, now.At, farming, level, fishing);
            Last = now;
            return;
        }
        double clock = Math.Max(0, (now.At - last.At).TotalMinutes);
        var from = last;
        if (now.Run < last.Run - 1 || now.Kills < last.Kills)
        {
            if (last.Kills > 0 || last.Exp > 0 || last.Run > 2)
                Before = last;
            from = new GrowthMark(last.At, 0, 0, 0, 0, 0, 0);
        }
        if (now.Run - from.Run > clock + 3)
        {
            // More run time than time passed: the run from before the restart goes on.
            from = Before is { } b && now.Run >= b.Run - 1 && now.Kills >= b.Kills ? b with { Run = Math.Min(b.Run, now.Run) } : now;
            Before = null;
        }
        Add(now.Kills - from.Kills, now.Exp - from.Exp, now.Yang - from.Yang, now.Deaths - from.Deaths, now.Run - from.Run, now.At, farming, level, fishing);
        if (farming && place != null)
            FarmPlaces.Add(Places, place, now.At, now.Run - from.Run, now.Kills - from.Kills, now.Exp - from.Exp, now.Yang - from.Yang, now.Deaths - from.Deaths,
                now.Potions - from.Potions, level);
        Last = now;
    }

    /// <summary>Earnings of the <paramref name="minutes"/> up to <paramref name="end"/>, shared out over the hours they fall in.</summary>
    internal void Add(int kills, long exp, long yang, int deaths, double minutes, DateTime end, bool farming, int level, bool fishing = false)
    {
        (kills, exp, yang, deaths, minutes) = (Math.Max(0, kills), Math.Max(0, exp), Math.Max(0, yang), Math.Max(0, deaths), Math.Max(0, minutes));
        if (kills == 0 && exp == 0 && yang == 0 && deaths == 0 && minutes == 0)
            return;
        var start = end.AddMinutes(-minutes);
        double done = 0;
        for (var hour = HourOf(start); hour <= end; hour = hour.AddHours(1))
        {
            var till = hour.AddHours(1) < end ? hour.AddHours(1) : end;
            var since = hour > start ? hour : start;
            double share = minutes > 0 ? (till - since).TotalMinutes / minutes : 1, next = till == end ? 1 : Math.Min(1, done + share);
            long Part(long all) => (long)Math.Round(all * next) - (long)Math.Round(all * done);
            var h = Of(hour);
            h.Kills += (int)Part(kills);
            h.Exp += Part(exp);
            h.Yang += Part(yang);
            h.Deaths += (int)Part(deaths);
            if (farming)
                h.Farm += minutes * (next - done);
            else
            {
                h.Other += minutes * (next - done);
                if (fishing)
                    h.Fishing += minutes * (next - done);
            }
            if (level > 0)
                h.Level = level;
            done = next;
            if (till == end)
                break;
        }
    }

    internal static DateTime HourOf(DateTime t) => new(t.Year, t.Month, t.Day, t.Hour, 0, 0);

    private GrowthHour Of(DateTime hour)
    {
        int at = Hours.FindLastIndex(h => h.At <= hour);
        if (at >= 0 && Hours[at].At == hour)
            return Hours[at];
        var fresh = new GrowthHour { At = hour };
        Hours.Insert(at + 1, fresh);
        return fresh;
    }

    // ── The runs written in the logs ("Oturum: 60 dk · 794 mob (793/sa) · 584.571 EXP (…) · 11.119 yang · 251 iksir · 0 ölüm") ──

    [GeneratedRegex(@"^(\d{4}-\d\d-\d\d) \[(\d\d:\d\d:\d\d)\] Oturum: ([\d.]+) dk · ([\d.]+) mob .*?· ([\d.]+) EXP .*?· ([\d.]+) yang .*?· ([\d.]+) ölüm")]
    private static partial Regex RunLine();
    [GeneratedRegex(@"\(Sv (\d+)\)")]
    private static partial Regex LevelIn();

    /// <summary>The runs of a log that ended before <paramref name="until"/>. A run written again after an update holds what it
    /// had before: only what was added counts. A new run starts after the line before it; one that would have started earlier
    /// is the same run (its clock stands during breaks, so its start seems to move on).</summary>
    internal void TakeLog(IEnumerable<string> lines, DateTime until)
    {
        GrowthMark? before = null;
        foreach (string line in lines)
        {
            if (!line.Contains("Oturum: ", StringComparison.Ordinal) || RunLine().Match(line) is not { Success: true } m
                || !DateTime.TryParseExact(m.Groups[1].Value + " " + m.Groups[2].Value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
                || at >= until)
                continue;
            long N(int group) => long.TryParse(m.Groups[group].Value.Replace(".", ""), out long n) ? n : 0;
            var mark = new GrowthMark(at, N(3), (int)N(4), N(5), N(6), (int)N(7));
            var start = at.AddMinutes(-mark.Run);
            int level = LevelIn().Match(line) is { Success: true } l ? int.Parse(l.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
            var from = before is { } b && start < b.At.AddMinutes(-2) && mark.Kills >= b.Kills && mark.Run >= b.Run
                ? b : new GrowthMark(start, 0, 0, 0, 0, 0);
            Add(mark.Kills - from.Kills, mark.Exp - from.Exp, mark.Yang - from.Yang, mark.Deaths - from.Deaths, mark.Run - from.Run, at, mark.Kills > 0, level);
            before = mark;
        }
    }

    /// <summary>"9 sa 10 dk" → 550.</summary>
    internal static double Minutes(string run)
    {
        double all = 0;
        foreach (Match m in RunPart().Matches(run))
            all += double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * m.Groups[2].Value switch { "gün" => 1440, "sa" => 60, _ => 1 };
        return all;
    }

    [GeneratedRegex(@"(\d+) (gün|sa|dk)")]
    private static partial Regex RunPart();

    // ── Files ──

    private static readonly object Gate = new();
    private static readonly Dictionary<string, (Growth Kept, DateTime SavedAt, DateTime Stamp)> Open = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A bot's counters came: put into its file, written once a minute.</summary>
    public static void Took(string folder, string name, double run, int kills, long exp, long yang, int deaths, bool farming, int level, DateTime now, long? money = null, double[]? use = null, int? potions = null, PlaceNote? place = null, int? bonus = null, bool fishing = false)
    {
        lock (Gate)
        {
            string path = Path.Combine(folder, name + FileEnd);
            var stamp = File.GetLastWriteTimeUtc(path);
            if (!Open.TryGetValue(path, out var at) || at.Stamp != stamp)
                at = (Load(path) ?? FromLogs(folder, name, now.AddMinutes(2 - run)), DateTime.MinValue, stamp);
            at.Kept.Note(new GrowthMark(now, run, kills, exp, yang, deaths, potions), farming, level, place, fishing);
            if (money != null && at.Kept.Hours.Count > 0)
                at.Kept.Of(HourOf(now)).Money = money;
            if (bonus is int percent && farming)
                at.Kept.Of(HourOf(now)).NoteBonus(percent);
            if (use != null)
                at.Kept.NoteUse(use, now);
            if (now - at.SavedAt >= TimeSpan.FromMinutes(1))
            {
                at.Kept.PutAway(now.AddDays(-KeepDays));
                Trouble.WriteSafely(path, JsonSerializer.Serialize(at.Kept));
                (at.SavedAt, at.Stamp) = (now, File.GetLastWriteTimeUtc(path));
            }
            Open[path] = at;
        }
    }

    /// <summary>Hours and places before <paramref name="until"/> taken out, what they held added to their month.</summary>
    internal void PutAway(DateTime until)
    {
        GrowthHour Month(DateTime at)
        {
            var start = new DateTime(at.Year, at.Month, 1);
            if (Older.Find(m => m.At == start) is not { } month)
                Older.Add(month = new GrowthHour { At = start });
            return month;
        }
        foreach (var h in Hours.Where(h => h.At < until))
        {
            var m = Month(h.At);
            m.Farm += h.Farm;
            m.Other += h.Other;
            m.Fishing += h.Fishing;
            m.Kills += h.Kills;
            m.Exp += h.Exp;
            m.Yang += h.Yang;
            m.Deaths += h.Deaths;
            m.Level = Math.Max(m.Level, h.Level);
        }
        foreach (var d in Places.Where(d => d.Day < until))
            Month(d.Day).Potions += d.Potions;
        Hours.RemoveAll(h => h.At < until);
        Places.RemoveAll(d => d.Day < until);
    }

    private static Growth FromLogs(string folder, string name, DateTime until)
    {
        var growth = new Growth();
        growth.TakeLog(new[] { UI.AllLogs.OldEnd, UI.AllLogs.LogEnd }.Select(end => Path.Combine(folder, name + end)).Where(File.Exists).SelectMany(ReadShared), until);
        return growth;
    }

    internal static IEnumerable<string> ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
            yield return line;
    }

    internal static Growth? Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<Growth>(File.ReadAllText(path)) : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>Every character with a history, by name (one whose PARDUS hasn't written since: out of its log).</summary>
    public static SortedDictionary<string, Growth> All(string folder)
    {
        var all = new SortedDictionary<string, Growth>(StringComparer.CurrentCultureIgnoreCase);
        if (!Directory.Exists(folder))
            return all;
        foreach (string file in Directory.EnumerateFiles(folder, "*" + UI.AllLogs.LogEnd).Concat(Directory.EnumerateFiles(folder, "*" + FileEnd)))
        {
            string name = Path.GetFileName(file);
            name = name.EndsWith(FileEnd, StringComparison.OrdinalIgnoreCase) ? name[..^FileEnd.Length] : name[..^UI.AllLogs.LogEnd.Length];
            if (all.ContainsKey(name))
                continue;
            try
            {
                if ((Load(Path.Combine(folder, name + FileEnd)) ?? FromLogs(folder, name, DateTime.MaxValue)) is { Hours.Count: > 0 } growth)
                    all[name] = growth;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return all;
    }

    // ── What the window shows ──

    internal enum Span { Today, Yesterday, Week, Month, All }

    /// <summary>The span's start and end, and whether its bars are hours (else days).</summary>
    internal static (DateTime From, DateTime To, bool Hourly) Range(Span span, DateTime now) => span switch
    {
        Span.Today => (now.Date, now.Date.AddDays(1), true),
        Span.Yesterday => (now.Date.AddDays(-1), now.Date, true),
        Span.Week => (now.Date.AddDays(-6), now.Date.AddDays(1), false),
        Span.All => (DateTime.MinValue, now.Date.AddDays(1), false),
        _ => (now.Date.AddDays(-29), now.Date.AddDays(1), false),
    };

    /// <summary>The time before a span: as long, up to the same moment (today against yesterday until now); nothing before the whole time.</summary>
    internal static (DateTime From, DateTime To) RangeBefore(Span span, DateTime now)
    {
        var (from, to, _) = Range(span, now);
        return span == Span.All ? (DateTime.MinValue, DateTime.MinValue) : (from - (to - from), span == Span.Yesterday ? from : from - (to - from) + (now - from));
    }

    internal sealed record Sum(double Farm, double Other, int Kills, long Exp, long Yang, int Deaths, int Level, double[]? Use = null, double Fishing = 0)
    {
        public double Market => Math.Max(0, Other - Fishing);
        /// <summary>The share (0–1) of the time told that went on a kind; null: too little told.</summary>
        public double? Share(TimeUse.Kind kind) => Use is { } u && u.Sum() is >= 5 and var all ? u[(int)kind] / all : null;
        public double? ExpHour => Farm >= 5 ? Exp / (Farm / 60) : null;
        public double? KillHour => Farm >= 5 ? Kills / (Farm / 60) : null;
        public double? YangHour => Farm >= 5 ? Yang / (Farm / 60) : null;
    }

    internal static Sum SumOf(IEnumerable<GrowthHour> hours)
    {
        var all = hours.ToList();
        return new(all.Sum(h => h.Farm), all.Sum(h => h.Other), all.Sum(h => h.Kills), all.Sum(h => h.Exp), all.Sum(h => h.Yang), all.Sum(h => h.Deaths),
            all.Select(h => h.Level).DefaultIfEmpty(0).Max(),
            all.Where(h => h.Use?.Length == TimeUse.Names.Length).Select(h => h.Use!).ToList() is { Count: > 0 } told
                ? [.. Enumerable.Range(0, TimeUse.Names.Length).Select(i => told.Sum(u => u[i]))] : null, all.Sum(h => h.Fishing));
    }

    public IEnumerable<GrowthHour> Within(DateTime from, DateTime to) => Older.Concat(Hours).Where(h => h.At >= from && h.At < to);

    /// <summary>Potions an hour on whole days, out of the minutes they were counted in only; null: too little counted.</summary>
    public double? PotionHour(DateTime from, DateTime to)
    {
        var days = Places.Where(d => d.Day >= from && d.Day < to).ToList();
        return days.Sum(d => d.PotionMinutes) is >= 5 and var minutes ? days.Sum(d => d.Potions) / (minutes / 60) : null;
    }

    /// <summary>Potions drunk on whole days (<paramref name="from"/> and <paramref name="to"/> are midnights).</summary>
    public int PotionsIn(DateTime from, DateTime to) => Within(from, to).Sum(h => h.Potions) + Places.Where(d => d.Day >= from && d.Day < to).Sum(d => d.Potions);
}
