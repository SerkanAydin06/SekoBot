using System.Text;
using System.Text.Json;

namespace SekoBot.Bot;

/// <summary>One day's prices of an item in the market (per piece).</summary>
/// <param name="Average">The day's market price (<see cref="MarketPrice"/>); before 0.4.1173 the trimmed average.</param>
/// <param name="Way">3: the market price where most sellers are (2026-12-18); 2: the middle of all sellers (a parked price
/// could be taken for it with few sellers), 0: the old average — neither compared with it.</param>
internal sealed record DayPrice(string Day, double Min, double Average, int Listings, int Way = 0);

/// <summary>
/// How an item's price went over the days: for every item name the day's cheapest and average price
/// (per piece) and how many were for sale, one entry per day (the last reading of the day counts),
/// kept 90 days. One file per map (pazar/pazar-gecmis-[map].json), written with the market list.
/// </summary>
internal sealed class MarketHistory
{
    internal const int KeepDays = 90;
    private readonly Dictionary<string, List<DayPrice>> _items = new(StringComparer.CurrentCultureIgnoreCase);
    private readonly object _gate = new();

    public int Items { get { lock (_gate) return _items.Count; } }

    /// <summary>Today's prices from the market list now (replaces what today had).</summary>
    public void Record(IEnumerable<ItemStats> stats, DateTime now)
    {
        string day = now.ToString("yyyy-MM-dd");
        string oldest = now.AddDays(-KeepDays).ToString("yyyy-MM-dd");
        lock (_gate)
            foreach (var s in stats)
            {
                // One-of-a-kind bonused items have no price to follow (thousands of them would only fill the file).
                if (!s.Sure && s.Name.Contains(MarketPrice.BonusMark, StringComparison.Ordinal))
                    continue;
                if (!_items.TryGetValue(s.Name, out var days))
                    _items[s.Name] = days = [];
                days.RemoveAll(d => d.Day == day || string.CompareOrdinal(d.Day, oldest) < 0);
                days.Add(new DayPrice(day, s.Min, s.Average, s.Listings, MarketWay));
            }
    }

    /// <summary>The item's days, oldest first (empty: never seen).</summary>
    public List<DayPrice> Of(string name)
    {
        lock (_gate)
            return _items.TryGetValue(name, out var days) ? [.. days.OrderBy(d => d.Day, StringComparer.Ordinal)] : [];
    }

    /// <summary>The way prices are worked out now (see <see cref="DayPrice.Way"/>).</summary>
    internal const int MarketWay = 3;

    /// <summary>The average price of the last <paramref name="days"/> days known, oldest first (the small lines in the lists).</summary>
    public double[] Curve(string name, int days) => [.. Of(name).Where(d => d.Way == MarketWay).TakeLast(days).Select(d => d.Average)];

    /// <summary>The market price of the days before <paramref name="today"/> within a week (the usual price's history).</summary>
    public List<double> WeekBefore(string name, DateTime today)
    {
        string from = today.AddDays(-7).ToString("yyyy-MM-dd"), now = today.ToString("yyyy-MM-dd");
        return [.. Of(name).Where(d => d.Way == MarketWay && string.CompareOrdinal(d.Day, from) >= 0 && string.CompareOrdinal(d.Day, now) < 0)
            .Select(d => d.Average)];
    }

    /// <summary>The market price now against about a week ago (the oldest day within 8 days): +0.12 = 12 % dearer.
    /// Null when there is no earlier day worked out the same way (an old average against a market price would be a
    /// made-up move).</summary>
    public double? Trend(string name)
    {
        var days = Of(name).Where(d => d.Way == MarketWay).ToList();
        if (days.Count < 2)
            return null;
        var last = days[^1];
        string from = DateTime.Parse(last.Day).AddDays(-8).ToString("yyyy-MM-dd");
        var before = days.FirstOrDefault(d => string.CompareOrdinal(d.Day, from) >= 0 && d.Day != last.Day);
        return before == null || before.Average <= 0 ? null : last.Average / before.Average - 1;
    }

    private static bool ByKindsOnly(string key) => MarketPrice.NameOf(key) is { } name && name.Length < key.Length &&
        MarketPrice.Bonuses(key[(name.Length + MarketPrice.BonusMark.Length)..]).All(b => b.Value == 0);

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static string File(string folder, string map) =>
        Path.Combine(folder, "pazar-gecmis-" + string.Concat(map.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".json");

    public void Save(string folder, string map)
    {
        // Days another PARDUS / computer wrote (the shared pool) are kept.
        var disk = Load(folder, map);
        string json;
        lock (_gate)
        {
            foreach (var (name, days) in disk._items)
            {
                if (!_items.TryGetValue(name, out var mine))
                    _items[name] = mine = [];
                foreach (var day in days.Where(d => !mine.Any(m => m.Day == d.Day)))
                    mine.Add(day);
            }
            json = JsonSerializer.Serialize(_items, Json);
        }
        Directory.CreateDirectory(folder);
        Config.Trouble.WriteSafely(File(folder, map), json);
    }

    public static MarketHistory Load(string folder, string map)
    {
        var history = new MarketHistory();
        try
        {
            string file = File(folder, map);
            if (System.IO.File.Exists(file) &&
                JsonSerializer.Deserialize<Dictionary<string, List<DayPrice>>>(Config.Trouble.ReadPatiently(file), Json) is { } items)
                foreach (var (name, days) in items)
                    // Before 2026-12-17 bonused items were told apart by the kinds alone ("… ✦ Max. HP"): not comparable.
                    if (!ByKindsOnly(name))
                        history._items[name] = days;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return history;
    }
}
