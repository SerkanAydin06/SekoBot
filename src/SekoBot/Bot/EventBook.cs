using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using SekoBot.Config;

namespace SekoBot.Bot;

/// <summary>Of one item on one day: seen on the ground, lost, and found to be somebody else's.</summary>
internal sealed class EventCount
{
    public int Seen { get; set; }
    public int Missed { get; set; }
    public int Others { get; set; }

    public int Got => Math.Max(0, Seen - Missed - Others);
}

/// <summary>
/// The special items (event items, chests, books…) every bot saw on the ground and those it didn't get, a day at a time, read
/// from the lines of their logs as they come (tum-gunlukler\etkinlik-defteri.json); the first time from the logs kept.
/// </summary>
internal sealed partial class EventBook
{
    public const string FileName = "etkinlik-defteri.json";
    internal const int KeepDays = 90;

    /// <summary>Bot → day ("2026-12-24") → item name.</summary>
    public Dictionary<string, Dictionary<string, Dictionary<string, EventCount>>> Bots { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"^(\d{4}-\d\d-\d\d) \[\d\d:\d\d:\d\d\] (?:🎁 Yere düştü: (?<seen>.+) \([\d.,]+ m\) — alınıyor\.|⭐ Alınamadı: (?<lost>.+?) — (?<why>.+))$")]
    private static partial Regex Line();

    /// <returns>Whether the line told something.</returns>
    internal bool Take(string bot, string line)
    {
        if (!line.Contains("🎁 Yere", StringComparison.Ordinal) && !line.Contains("⭐ Alınamadı", StringComparison.Ordinal) || Line().Match(line.TrimEnd()) is not { Success: true } m)
            return false;
        bool seen = m.Groups["seen"].Success;
        if (!Bots.TryGetValue(bot, out var days))
            Bots[bot] = days = [];
        string day = m.Groups[1].Value, name = (seen ? m.Groups["seen"] : m.Groups["lost"]).Value;
        if (!days.TryGetValue(day, out var items))
            days[day] = items = [];
        if (!items.TryGetValue(name, out var count))
            items[name] = count = new();
        if (seen)
            count.Seen++;
        else if (m.Groups["why"].Value.Contains("başkasınındı", StringComparison.Ordinal))
            count.Others++;
        else
            count.Missed++;
        return true;
    }

    /// <summary>One bot's items of the days from <paramref name="from"/> to before <paramref name="to"/>.</summary>
    public Dictionary<string, EventCount> Within(string bot, DateTime from, DateTime to)
    {
        var sum = new Dictionary<string, EventCount>();
        foreach (var (day, items) in Bots.GetValueOrDefault(bot) ?? [])
            if (DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) && at >= from.Date && at < to)
                foreach (var (name, c) in items)
                {
                    if (!sum.TryGetValue(name, out var all))
                        sum[name] = all = new();
                    (all.Seen, all.Missed, all.Others) = (all.Seen + c.Seen, all.Missed + c.Missed, all.Others + c.Others);
                }
        return sum;
    }

    // ── The file ──

    private static readonly object Gate = new();
    private static (string Folder, EventBook Book, DateTime Stamp)? _open;

    /// <summary>Lines of a bot's log just came (before they are written into its log).</summary>
    public static void Took(string folder, string bot, IReadOnlyList<string> lines)
    {
        lock (Gate)
        {
            string path = Path.Combine(folder, FileName);
            var stamp = File.GetLastWriteTimeUtc(path);
            bool any = false;
            EventBook book;
            if (_open is { } o && o.Folder == folder && o.Stamp == stamp)
                book = o.Book;
            else if (Load(path) is { } kept)
                book = kept;
            else
                (book, any) = (FromLogs(folder), true);
            foreach (string line in lines)
                any |= book.Take(bot, line);
            if (any)
            {
                string oldest = DateTime.Today.AddDays(-KeepDays).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                foreach (var days in book.Bots.Values)
                    foreach (string old in days.Keys.Where(d => string.CompareOrdinal(d, oldest) < 0).ToList())
                        days.Remove(old);
                Trouble.WriteSafely(path, JsonSerializer.Serialize(book));
                stamp = File.GetLastWriteTimeUtc(path);
            }
            _open = (folder, book, stamp);
        }
    }

    internal static EventBook? Load(string path)
    {
        try
        {
            if (!File.Exists(path) || JsonSerializer.Deserialize<EventBook>(File.ReadAllText(path)) is not { } book)
                return null;
            book.Bots = new(book.Bots, StringComparer.OrdinalIgnoreCase);
            return book;
        }
        catch (JsonException) { return null; }
    }

    private static EventBook FromLogs(string folder)
    {
        var book = new EventBook();
        if (Directory.Exists(folder))
            foreach (string end in new[] { UI.AllLogs.OldEnd, UI.AllLogs.LogEnd })
                foreach (string file in Directory.EnumerateFiles(folder, "*" + end))
                    foreach (string line in Growth.ReadShared(file))
                        book.Take(Path.GetFileName(file)[..^end.Length], line);
        return book;
    }

    /// <summary>For the window.</summary>
    public static EventBook Read(string folder)
    {
        try { return Load(Path.Combine(folder, FileName)) ?? FromLogs(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new(); }
    }
}
