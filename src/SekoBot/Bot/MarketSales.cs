using System.Text;
using System.Text.Json;

namespace SekoBot.Bot;

/// <summary>
/// What changed in a shop between two readings (the user 2026-12-18: "hepsini yapalım" — the real prices things sell for):
/// <see cref="Sold"/>: gone from the shop (or fewer in the stack) — sold, or taken back, the market can't tell;
/// <see cref="Down"/> / <see cref="Up"/>: the same item at another price (<see cref="Old"/> before).
/// </summary>
/// <param name="Name">The item's name (a skill book with its skill), as in the market list.</param>
/// <param name="Price">The price of one piece (a sale: what it was sold at; a price change: the new price).</param>
/// <param name="Count">Pieces sold (a price change: the stack).</param>
internal sealed record MarketSale(DateTime At, string Kind, string Seller, string Name, string Bonuses, double Price, int Count, double Old = 0)
{
    public const string Sold = "satildi", Down = "dustu", Up = "artti";

    /// <summary>The price group (<see cref="MarketPrice.Key"/>).</summary>
    public string Key => MarketPrice.Key(Name, Bonuses);
}

/// <summary>
/// The sales and price changes seen in the market of one map: a shop read again is compared with its last reading
/// (<see cref="Compare"/>). Kept 14 days in pazar/[server]/pazar-satislar-[map].json; the days another PARDUS wrote are
/// kept on saving (the shared pool).
/// </summary>
internal sealed class MarketSales
{
    internal const int KeepDays = 14;
    /// <summary>Two readings further apart than this say nothing sure of what sold in between.</summary>
    internal static readonly TimeSpan LongestGap = TimeSpan.FromHours(24);

    private readonly List<MarketSale> _all = [];
    private readonly object _gate = new();
    public bool Changed { get; private set; }

    public void Add(IEnumerable<MarketSale> sales)
    {
        lock (_gate)
            foreach (var sale in sales)
            {
                _all.Add(sale);
                Changed = true;
            }
    }

    public List<MarketSale> All()
    {
        lock (_gate)
            return [.. _all];
    }

    /// <summary>
    /// A shop's items now against its last reading: items gone or fewer in a stack are sold, the same item at another
    /// price is a price change. Items are told apart by name, bonuses and socket; the same item twice in a shop pairs up
    /// cheapest with cheapest. Nothing when the shop is empty now (closed out or emptied at once: not sales), when the
    /// seller is another or the last reading is too old.
    /// </summary>
    internal static List<MarketSale> Compare(MarketBook.Shop before, string seller, IReadOnlyList<MarketBook.Item> now, DateTime at)
    {
        var sales = new List<MarketSale>();
        if (now.Count == 0 || before.Items.Count == 0 || !string.Equals(before.Owner, seller, StringComparison.Ordinal)
            || at - before.Seen > LongestGap || at <= before.Seen)
            return sales;
        static string KeyOf(MarketBook.Item i) => $"{i.Name}|{i.Bonuses}|{i.Socket}";
        // A skill book read before its skill was known is named only "Beceri Kitabı": not the same item as the book read
        // now, so it'd look sold (2026-12-18: 4.751 of 4.867 "sales"). Such names are left out on both sides.
        var after = now.Where(i => BotEngine.PricedByName(i.Name)).GroupBy(KeyOf).ToDictionary(g => g.Key, g => g.OrderBy(i => i.UnitPrice).ToList());
        foreach (var group in before.Items.Where(i => BotEngine.PricedByName(i.Name)).GroupBy(KeyOf))
        {
            var old = group.OrderBy(i => i.UnitPrice).ToList();
            var left = after.TryGetValue(group.Key, out var list) ? [.. list] : new List<MarketBook.Item>();
            // 1) The very same listing: nothing happened.
            foreach (var o in old.ToList())
                if (left.FirstOrDefault(n => n.Price == o.Price && n.Count == o.Count) is { } same)
                {
                    old.Remove(o);
                    left.Remove(same);
                }
            // 2) The same price a piece, fewer in the stack: those sold.
            foreach (var o in old.ToList())
                if (left.FirstOrDefault(n => Math.Abs(n.UnitPrice - o.UnitPrice) < 0.5) is { } fewer)
                {
                    if (fewer.Count < o.Count)
                        sales.Add(new MarketSale(at, MarketSale.Sold, seller, o.Name, o.Bonuses, o.UnitPrice, o.Count - fewer.Count));
                    old.Remove(o);
                    left.Remove(fewer);
                }
            // 3) Still there at another price: a price change.
            for (int i = 0; i < old.Count && i < left.Count; i++)
                sales.Add(new MarketSale(at, left[i].UnitPrice < old[i].UnitPrice ? MarketSale.Down : MarketSale.Up, seller,
                    old[i].Name, old[i].Bonuses, left[i].UnitPrice, left[i].Count, old[i].UnitPrice));
            // 4) Gone: sold.
            foreach (var o in old.Skip(left.Count))
                sales.Add(new MarketSale(at, MarketSale.Sold, seller, o.Name, o.Bonuses, o.UnitPrice, o.Count));
        }
        return sales;
    }

    /// <summary>An item's real sales over the last days: the middle price a piece (each sale once, whatever the
    /// pieces), the pieces and sales, and when it sold last.</summary>
    internal sealed record SoldItem(string Key, double Price, int Pieces, int Sales, DateTime Last);

    /// <summary>The items sold within <paramref name="days"/>, the most sales first.</summary>
    public List<SoldItem> SoldSince(DateTime now, int days = 7)
    {
        var from = now.AddDays(-days);
        return [.. All().Where(s => s.Kind == MarketSale.Sold && s.At >= from).GroupBy(s => s.Key, MarketBook.NameComparer)
            .Select(g => new SoldItem(g.Key, MarketPrice.Median([.. g.Select(s => s.Price).Order()]), g.Sum(s => s.Count), g.Count(), g.Max(s => s.At)))
            .OrderByDescending(s => s.Sales).ThenByDescending(s => s.Last)];
    }

    /// <summary>Per seller: how many prices they cut and raised and how many sold within <paramref name="hours"/>.</summary>
    public Dictionary<string, (int Down, int Up, int Sold)> BySeller(DateTime now, int hours = 24)
    {
        var from = now.AddHours(-hours);
        return All().Where(s => s.At >= from).GroupBy(s => s.Seller, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (g.Count(s => s.Kind == MarketSale.Down), g.Count(s => s.Kind == MarketSale.Up), g.Count(s => s.Kind == MarketSale.Sold)), StringComparer.Ordinal);
    }

    // ── File ──

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static string File(string folder, string map) =>
        Path.Combine(folder, "pazar-satislar-" + string.Concat(map.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".json");

    private static string Same(MarketSale s) => $"{s.At.Ticks}|{s.Kind}|{s.Seller}|{s.Name}|{s.Bonuses}|{s.Price}|{s.Count}";

    /// <summary>Written with what another PARDUS wrote meanwhile (each change once); older than <see cref="KeepDays"/> left out.</summary>
    public void Save(string folder, string map, DateTime now)
    {
        var disk = Load(folder, map);
        string json;
        lock (_gate)
        {
            var known = _all.Select(Same).ToHashSet();
            _all.AddRange(disk._all.Where(s => known.Add(Same(s))));
            _all.RemoveAll(s => s.At < now.AddDays(-KeepDays));
            _all.Sort((a, b) => a.At.CompareTo(b.At));
            json = JsonSerializer.Serialize(_all, Json);
            Changed = false;
        }
        Directory.CreateDirectory(folder);
        System.IO.File.WriteAllText(File(folder, map), json, new UTF8Encoding(false));
    }

    public static MarketSales Load(string folder, string map)
    {
        var sales = new MarketSales();
        try
        {
            string file = File(folder, map);
            if (System.IO.File.Exists(file) && JsonSerializer.Deserialize<List<MarketSale>>(System.IO.File.ReadAllText(file), Json) is { } all)
                sales._all.AddRange(all.Where(s => s.Name is { Length: > 0 } && BotEngine.PricedByName(s.Name)));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return sales;
    }
}
