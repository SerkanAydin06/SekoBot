using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using SekoBot.Config;
using SekoBot.UI;

namespace SekoBot.Bot;

/// <summary>The delay to the game's server over one stretch: five minutes, or an hour once it is two days old.</summary>
internal sealed class LinkStep
{
    /// <summary>Where the stretch begins (UTC: the machines' clocks and zones differ).</summary>
    public DateTime At { get; set; }
    /// <summary>Answers and asks without one.</summary>
    public int N { get; set; }
    public int Lost { get; set; }
    public double Sum { get; set; }
    /// <summary>How far each answer was from the one before, together: the swaying.</summary>
    public double Sway { get; set; }
    public int Min { get; set; }
    public int Max { get; set; }
    /// <summary>Times thrown out of the game, times the outside address changed (counted out of the log by the computer).</summary>
    public int Drops { get; set; }
    public int Moves { get; set; }

    [JsonIgnore] public double? Mean => N > 0 ? Sum / N : null;

    public LinkStep Copy() => (LinkStep)MemberwiseClone();

    public void Add(LinkStep o)
    {
        (Min, Max) = o.N == 0 ? (Min, Max) : N == 0 ? (o.Min, o.Max) : (Math.Min(Min, o.Min), Math.Max(Max, o.Max));
        N += o.N;
        Lost += o.Lost;
        Sum += o.Sum;
        Sway += o.Sway;
        Drops += o.Drops;
        Moves += o.Moves;
    }
}

/// <summary>On the bot's machine: the measured delays put together by five minutes (sent along with its state).</summary>
internal sealed class LinkMeter
{
    internal const int Minutes = 5, Sent = 4;
    private readonly object _gate = new();
    private readonly List<LinkStep> _steps = [];
    private int? _last;

    public static DateTime StepOf(DateTime utc, int minutes = Minutes) => new(utc.Ticks - utc.Ticks % TimeSpan.FromMinutes(minutes).Ticks, DateTimeKind.Utc);

    /// <param name="ms">Null: asked, no answer.</param>
    public void Add(DateTime utc, int? ms)
    {
        lock (_gate)
        {
            var at = StepOf(utc);
            if (_steps.Count == 0 || _steps[^1].At != at)
            {
                _steps.RemoveAll(s => s.At >= at); // the clock was set back
                _steps.Add(new LinkStep { At = at });
                if (_steps.Count > Sent)
                    _steps.RemoveAt(0);
            }
            _steps[^1].Add(ms is int v ? new LinkStep { N = 1, Sum = v, Min = v, Max = v, Sway = _last is int l ? Math.Abs(v - l) : 0 } : new LinkStep { Lost = 1 });
            _last = ms ?? _last;
        }
    }

    public LinkStep[]? Recent()
    {
        lock (_gate)
            return _steps.Count == 0 ? null : [.. _steps.Select(s => s.Copy())];
    }
}

/// <summary>
/// "Analiz" → Ping: every bot's delay to the game's server over the weeks (the user 2026-12-24: "görelim uzun zamandaki
/// dalgalanmaları"), with the times it was thrown out of the game and its address changed. Kept by the computer that collects
/// the logs, a file a bot.
/// </summary>
internal sealed class LinkBook
{
    public const string FileEnd = ".baglanti.json";
    internal const int KeepDays = 60;
    internal static readonly TimeSpan Fine = TimeSpan.FromHours(48);

    /// <summary>The VPN its machine was last seen with ("" none known).</summary>
    public string Vpn { get; set; } = "";
    public List<LinkStep> Steps { get; set; } = [];

    private static readonly object Gate = new();
    private static readonly Dictionary<string, (LinkBook Book, DateTime SavedAt, DateTime Stamp)> Open = new(StringComparer.OrdinalIgnoreCase);

    internal static LinkBook Load(string path)
    {
        try { return File.Exists(path) && JsonSerializer.Deserialize<LinkBook>(File.ReadAllText(path)) is { Steps: not null } book ? book : new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    /// <summary>The news of a bot: its last stretches, and what its new log lines tell. On disk once a minute.</summary>
    public static void Took(string folder, string name, LinkStep[]? steps, string vpn, IEnumerable<string> lines, DateTime now)
    {
        string path = Path.Combine(folder, name + FileEnd);
        lock (Gate)
        {
            var stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
            if (!Open.TryGetValue(path, out var at) || at.Stamp != stamp)
            {
                var read = Load(path);
                if (stamp == default)
                    foreach (string end in new[] { AllLogs.OldEnd, AllLogs.LogEnd })
                        read.FromLog(Path.Combine(folder, name + end));
                at = (read, default, stamp);
            }
            bool changed = at.Book.FromLines(lines);
            if (vpn.Length > 0 && vpn != at.Book.Vpn)
                (at.Book.Vpn, changed) = (vpn, true);
            foreach (var step in steps ?? [])
                changed |= at.Book.Take(step, now.ToUniversalTime());
            if (changed && now - at.SavedAt >= TimeSpan.FromMinutes(1))
            {
                at.Book.Tidy(now.ToUniversalTime());
                Trouble.WriteSafely(path, JsonSerializer.Serialize(at.Book));
                (at.SavedAt, at.Stamp) = (now, File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default);
            }
            Open[path] = at;
        }
    }

    /// <summary>One of the bot's stretches, told again while it fills: the fuller one stays.</summary>
    internal bool Take(LinkStep step, DateTime utc)
    {
        step.At = DateTime.SpecifyKind(step.At, DateTimeKind.Utc);
        if (step.At > utc.AddMinutes(30) || step.At < utc - Fine + TimeSpan.FromHours(2))
            return false; // a clock far off
        var here = At(step.At);
        if (step.N + step.Lost <= here.N + here.Lost)
            return false;
        (here.N, here.Lost, here.Sum, here.Sway, here.Min, here.Max) = (step.N, step.Lost, step.Sum, step.Sway, step.Min, step.Max);
        return true;
    }

    private LinkStep At(DateTime at)
    {
        int i = Steps.FindLastIndex(s => s.At <= at);
        if (i >= 0 && Steps[i].At == at)
            return Steps[i];
        var made = new LinkStep { At = at };
        Steps.Insert(i + 1, made);
        return made;
    }

    /// <summary>Older than two days: by the hour; older than two months: gone.</summary>
    internal void Tidy(DateTime utc)
    {
        var fine = LinkMeter.StepOf(utc - Fine, 60);
        Steps = [.. Steps.Where(s => s.At >= utc.AddDays(-KeepDays) && s.At < fine).GroupBy(s => LinkMeter.StepOf(s.At, 60)).OrderBy(g => g.Key).Select(g => Sum(g, g.Key)),
            .. Steps.Where(s => s.At >= fine)];
    }

    internal static LinkStep Sum(IEnumerable<LinkStep> steps, DateTime at)
    {
        var all = new LinkStep { At = at };
        foreach (var s in steps)
            all.Add(s);
        return all;
    }

    private void FromLog(string path)
    {
        try
        {
            if (File.Exists(path))
                FromLines(File.ReadLines(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Thrown out of the game and address changes, out of the log.</summary>
    internal bool FromLines(IEnumerable<string> lines)
    {
        bool any = false;
        foreach (string line in lines)
        {
            bool move = line.Contains("🌐 IP değişti:", StringComparison.Ordinal);
            bool drop = !move && (line.Contains("Bot bekliyor: oyundan atıldı", StringComparison.Ordinal) || line.Contains("🎣 Oyundan atıldı", StringComparison.Ordinal)
                || line.Contains("🔌 Oyundan düşüldü (", StringComparison.Ordinal) || line.Contains(Native.LostLine.Told, StringComparison.Ordinal));
            if (!move && !drop || line.Length < 21
                || !DateTime.TryParseExact(line[..21], "yyyy-MM-dd '['HH:mm:ss']'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal | DateTimeStyles.AdjustToUniversal, out var at))
                continue;
            var step = At(LinkMeter.StepOf(at));
            if (move)
                step.Moves++;
            else
                step.Drops = 1; // told in more than one way
            any = true;
        }
        return any;
    }

    /// <summary>Every bot's book (what isn't on disk yet too).</summary>
    public static SortedDictionary<string, LinkBook> All(string folder)
    {
        var all = new SortedDictionary<string, LinkBook>(StringComparer.CurrentCultureIgnoreCase);
        if (!Directory.Exists(folder))
            return all;
        lock (Gate)
        {
            foreach (string path in Directory.EnumerateFiles(folder, "*" + FileEnd))
            {
                var from = Open.TryGetValue(path, out var at) && at.Stamp == File.GetLastWriteTimeUtc(path) ? at.Book : Load(path);
                all[Path.GetFileName(path)[..^FileEnd.Length]] = new LinkBook { Vpn = from.Vpn, Steps = [.. from.Steps.Select(s => s.Copy())] };
            }
        }
        return all;
    }

    /// <summary>The last <paramref name="count"/> stretches of so many minutes up to now; null where nothing was measured.</summary>
    public LinkStep?[] Line(DateTime utc, int minutes, int count)
    {
        var first = LinkMeter.StepOf(utc, minutes).AddMinutes(-(double)minutes * (count - 1));
        var line = new LinkStep?[count];
        foreach (var s in Steps)
        {
            double i = Math.Floor((s.At - first).TotalMinutes / minutes);
            if (i < 0 || i >= count)
                continue;
            (line[(int)i] ??= new LinkStep { At = first.AddMinutes(i * minutes) }).Add(s);
        }
        return line;
    }
}
