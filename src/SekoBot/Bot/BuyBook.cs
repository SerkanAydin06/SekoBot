using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using SekoBot.Config;

namespace SekoBot.Bot;

/// <summary>One thing a bot bought by itself in the market.</summary>
internal sealed record Purchase(DateTime At, string Bot, string Item, int Count, long Price, string Seller);

/// <summary>
/// What every bot bought by itself, read from the lines of their logs as they come (tum-gunlukler\alislar.json); the first
/// time from the logs kept.
/// </summary>
internal sealed partial class BuyBook
{
    public const string FileName = "alislar.json";
    internal const int KeepDays = 90;

    public List<Purchase> All { get; set; } = [];

    [GeneratedRegex(@"^(?<at>\d{4}-\d\d-\d\d \[\d\d:\d\d:\d\d\]) 🛍 Satın alındı: (?<item>.+?)(?: \((?<n>\d+) adet\))? — (?<price>.+?) yang, satıcı (?<who>.+) \(tanesi .+$")]
    private static partial Regex Line();

    /// <returns>Whether the line told something new.</returns>
    internal bool Take(string bot, string line)
    {
        if (!line.Contains("🛍 Satın alındı", StringComparison.Ordinal) || Line().Match(line.TrimEnd()) is not { Success: true } m
            || !DateTime.TryParseExact(m.Groups["at"].Value, "yyyy-MM-dd '['HH:mm:ss']'", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            || UI.YangText.Parse(m.Groups["price"].Value) is not long price)
            return false;
        var one = new Purchase(at, bot, m.Groups["item"].Value, m.Groups["n"].Success ? int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture) : 1, price, m.Groups["who"].Value);
        if (All.Contains(one))
            return false;
        All.Add(one);
        return true;
    }

    private static readonly object Gate = new();

    /// <summary>Lines of a bot's log just came (before they are written into its log).</summary>
    public static void Took(string folder, string bot, IReadOnlyList<string> lines)
    {
        lock (Gate)
        {
            string path = Path.Combine(folder, FileName);
            bool first = !File.Exists(path);
            if (!first && !lines.Any(l => l.Contains("🛍 Satın alındı", StringComparison.Ordinal)))
                return;
            var book = Load(path) ?? FromLogs(folder);
            bool any = first;
            foreach (string line in lines)
                any |= book.Take(bot, line);
            if (!any)
                return;
            book.All = [.. book.All.Where(p => p.At > DateTime.Now.AddDays(-KeepDays)).OrderBy(p => p.At)];
            Trouble.WriteSafely(path, JsonSerializer.Serialize(book));
        }
    }

    private static BuyBook? Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<BuyBook>(File.ReadAllText(path)) : null; }
        catch (JsonException) { return null; }
    }

    private static BuyBook FromLogs(string folder)
    {
        var book = new BuyBook();
        if (Directory.Exists(folder))
            foreach (string end in new[] { UI.AllLogs.OldEnd, UI.AllLogs.LogEnd })
                foreach (string file in Directory.EnumerateFiles(folder, "*" + end))
                    foreach (string line in Growth.ReadShared(file))
                        book.Take(Path.GetFileName(file)[..^end.Length], line);
        return book;
    }

    public static BuyBook Read(string folder)
    {
        try { return Load(Path.Combine(folder, FileName)) ?? FromLogs(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new(); }
    }
}
