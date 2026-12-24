using System.Text.Json;
using SekoBot.Config;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>A stack a character holds, or a thing it wears.</summary>
internal sealed record BagLot(int Vnum, int Count, string Bonuses = "", bool Worn = false);

/// <summary>What a character had when its PARDUS last told.</summary>
internal sealed record BagNote(DateTime At, long Money, BagLot[] Lots);

/// <summary>
/// What every character is worth: its yang, and its bag and equipment at the price such things really sell for in the market
/// (see <see cref="Price"/>). Each bot tells its bag to the computer with its state (tum-gunlukler\NAME.canta.json).
/// </summary>
internal static class Wealth
{
    public const string FileEnd = ".canta.json";

    internal enum From { None, Shop, Asked, Estimate, Sold }
    internal sealed record Line(string Name, string Bonuses, int Vnum, int Count, bool Worn, double Price, From From)
    {
        public double Worth => Price * Count;
    }

    internal sealed record Holder(string Name, DateTime At, long Money, List<Line> Lines, long? DayAgo)
    {
        public double Bag => Lines.Where(l => !l.Worn).Sum(l => l.Worth);
        public double Worn => Lines.Where(l => l.Worn).Sum(l => l.Worth);
        public double All => Money + Bag + Worn;
    }

    /// <summary>The bag as it goes to the computer: equal stacks together.</summary>
    public static BagLot[] Lots(IEnumerable<InventoryItem> items) =>
        [.. items.Where(i => i.Vnum > 0 && i.Slot > 0).GroupBy(i => (i.Vnum, Worn: i.Slot < CharacterProgress.FirstBagSlot, Bonuses: i.Bonuses is { Length: > 0 } b ? ItemBonuses.Describe(b) : ""))
            .Select(g => new BagLot(g.Key.Vnum, g.Sum(i => Math.Max(1, i.Count)), g.Key.Bonuses, g.Key.Worn))];

    /// <summary>A piece's price: the middle of the last week's real sales; else what is asked for it (the usual price, or
    /// what its bonuses make it worth), else what the shop NPC pays.</summary>
    internal static (double Price, From From) Price(string name, string bonuses, long shop, IReadOnlyDictionary<string, ItemStats> stats, IReadOnlyDictionary<string, MarketSales.SoldItem> sold)
    {
        if (BotEngine.PricedByName(name))
        {
            string key = MarketPrice.Key(name, bonuses);
            if (sold.TryGetValue(key, out var s) && s.Sales >= MobWorth.SureSales && s.Price > shop)
                return (s.Price, From.Sold);
            if (stats.TryGetValue(key, out var now))
            {
                if (now is { Agreed: true, Comparable: { Average: > 0 } c } && c.Average > shop)
                    return (c.Average, From.Asked);
                if (now.Estimate > shop)
                    return (now.Estimate, From.Estimate);
            }
        }
        return shop > 0 ? (shop, From.Shop) : (0, From.None);
    }

    public static List<Holder> Of(string folder, IReadOnlyDictionary<string, ItemStats> stats, IReadOnlyDictionary<string, MarketSales.SoldItem> sold, Func<string, bool> junk, DateTime now)
    {
        var all = new List<Holder>();
        if (!Directory.Exists(folder))
            return all;
        foreach (string file in Directory.EnumerateFiles(folder, "*" + FileEnd))
        {
            if (Load(file) is not { } note)
                continue;
            string name = Path.GetFileName(file)[..^FileEnd.Length];
            var lines = note.Lots.Select(l =>
            {
                string item = ItemBook.NameOf(l.Vnum);
                long shop = ItemBook.Get(l.Vnum)?.Sell ?? 0;
                var (price, from) = junk(item) ? (shop, From.Shop) : Price(item, l.Bonuses, shop, stats, sold);
                return new Line(item.Length > 0 ? item : $"Eşya {l.Vnum}", l.Bonuses, l.Vnum, l.Count, l.Worn, price, from);
            }).OrderByDescending(l => l.Worth).ThenBy(l => l.Name, StringComparer.CurrentCulture).ToList();
            // The money a day before: the last hour written down at least a day (at most two) ago.
            long? before = Growth.Load(Path.Combine(folder, name + Growth.FileEnd))?.Hours.LastOrDefault(h => h.Money != null && h.At <= now.AddHours(-24) && h.At > now.AddHours(-48))?.Money;
            all.Add(new Holder(name, note.At, note.Money, lines, before));
        }
        return [.. all.OrderByDescending(h => h.All)];
    }

    internal static BagNote? Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<BagNote>(File.ReadAllText(path)) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public static void Save(string folder, string name, BagNote note) => Trouble.WriteSafely(Path.Combine(folder, name + FileEnd), JsonSerializer.Serialize(note));
}
