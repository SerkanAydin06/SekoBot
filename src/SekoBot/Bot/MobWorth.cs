using SekoBot.Config;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>A kind of mob as the game describes it.</summary>
internal sealed class MobKind
{
    public string Name { get; set; } = "";
    public int Level { get; set; }
    public int Exp { get; set; }
    /// <summary>How it fights, by the game's table (null: written by an older PARDUS).</summary>
    public MobTraits? Traits { get; set; }
}

/// <summary>The kinds of mobs met on the maps visited (mob-bilgisi.json, shared by every PARDUS): their names and what they
/// give, known also without the game.</summary>
internal static class MobBook
{
    public const string FileName = "mob-bilgisi.json";
    private static string FilePath => Path.Combine(ProfileStore.Directory, FileName);
    private static IReadOnlyList<MobInfo>? _learnt;

    /// <summary>A map's mobs (each list once).</summary>
    public static void Learn(IReadOnlyList<MobInfo> mobs)
    {
        if (mobs.Count == 0 || ReferenceEquals(mobs, _learnt))
            return;
        _learnt = mobs;
        SharedFile.Update<Dictionary<int, MobKind>>(FilePath, book =>
        {
            foreach (var m in mobs.Where(m => m.Vnum > 0 && m.Name.Length > 0))
                book[m.Vnum] = new MobKind { Name = m.Name, Level = m.Level, Exp = m.Exp, Traits = m.Traits };
        });
    }

    public static Dictionary<int, MobKind> Load()
    {
        try
        {
            return File.Exists(FilePath) && System.Text.Json.JsonSerializer.Deserialize<Dictionary<int, MobKind>>(File.ReadAllText(FilePath)) is { } book ? book : [];
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { return []; }
    }
}

/// <summary>
/// What killing a mob is worth: its yang and every item it was seen to drop at the price that item really sold for in the
/// market (at least <see cref="SureSales"/> sales in a week; asked prices say little), else what the shop NPC pays.
/// </summary>
internal static class MobWorth
{
    internal const int SureSales = 3, SureKills = 200;

    internal sealed record Drop(int Vnum, string Name, int Count, double Chance, double Price, bool Market)
    {
        /// <summary>Yang a kill, from this item.</summary>
        public double Worth => Chance * Price;
    }

    internal sealed record Mob(string Map, int Vnum, string Name, int Level, int Exp, int Kills, double Yang, List<Drop> Drops)
    {
        public double Worth => Yang + Drops.Sum(d => d.Worth);
        public bool Sure => Kills >= SureKills;
    }

    /// <summary>The mobs with something to say, the most worth a kill first (too few kills: at the end).</summary>
    public static List<Mob> Of(Dictionary<string, Dictionary<int, MobDrops>> maps, IReadOnlyDictionary<int, MobKind> kinds, Func<int, (double Price, bool Market)> price)
    {
        var known = new Dictionary<int, (string, double, bool)>();
        (string Name, double Price, bool Market) Item(int vnum)
        {
            if (!known.TryGetValue(vnum, out var item))
            {
                var (p, market) = price(vnum);
                known[vnum] = item = (ItemBook.NameOf(vnum), p, market);
            }
            return item;
        }
        return [.. maps.Where(m => m.Key != "_none").SelectMany(m => m.Value.Where(k => k.Value.Kills > 0).Select(k =>
            {
                var kind = kinds.GetValueOrDefault(k.Key);
                return new Mob(m.Key, k.Key, kind?.Name ?? $"Mob {k.Key}", kind?.Level ?? 0, kind?.Exp ?? 0, k.Value.Kills, (double)k.Value.Yang / k.Value.Kills,
                    [.. k.Value.Items.Select(i =>
                    {
                        var item = Item(i.Key);
                        return new Drop(i.Key, item.Name, i.Value, (double)i.Value / k.Value.Kills, item.Price, item.Market);
                    }).OrderByDescending(d => d.Worth).ThenByDescending(d => d.Count)]);
            }))
            .OrderByDescending(m => m.Sure).ThenByDescending(m => m.Worth)];
    }

    /// <summary>The price of an item: the middle of its real sales, else the shop's.</summary>
    public static Func<int, (double, bool)> Prices(IReadOnlyDictionary<string, MarketSales.SoldItem> sold) => vnum =>
        ItemBook.Get(vnum) is not { } info ? (0, false)
        : sold.TryGetValue(info.Name, out var s) && s.Sales >= SureSales && s.Price > info.Sell ? (s.Price, true) : (info.Sell, false);
}

/// <summary>
/// How fast things sell and at what price, for putting up a shop: the sales seen in the last week against what stands in the
/// market now. (Gone from a shop counts as sold; the seller may also have taken it back.)
/// </summary>
internal static class SaleGuide
{
    internal enum Pace { Fast, Normal, Slow }

    /// <param name="Price">The middle price it sold at.</param>
    /// <param name="Days">Days until what stands in the market now is sold, at the last week's pace.</param>
    /// <param name="Suggest">The price to put it up at.</param>
    internal sealed record Row(string Key, string Name, string Bonuses, double Price, double? Asked, double? Cheapest, int Listings, int Sales, int Pieces,
        double PerDay, double Days, double Suggest, DateTime Last)
    {
        public Pace Pace => Days <= 2 ? Pace.Fast : Days <= 7 ? Pace.Normal : Pace.Slow;
        /// <summary>Yang a day changing hands.</summary>
        public double Turnover => Price * PerDay;
    }

    public static List<Row> Of(IEnumerable<MarketSales.SoldItem> sold, IReadOnlyDictionary<string, ItemStats> stats, double days, int least = 3)
    {
        days = Math.Clamp(days, 1, 7);
        return [.. sold.Where(s => s.Sales >= least && s.Price > 0).Select(s =>
        {
            var now = stats.GetValueOrDefault(s.Key);
            double perDay = s.Sales / days;
            string name = MarketPrice.NameOf(s.Key);
            double? cheapest = now?.Min;
            // Just under the cheapest while that is a sane price; a silly one (or nobody selling): what it sold at.
            double suggest = cheapest is double c && c >= s.Price * 0.6 && c <= s.Price * 1.4 ? Math.Max(1, c - 1) : s.Price;
            return new Row(s.Key, name, s.Key.Length > name.Length ? s.Key[(name.Length + MarketPrice.BonusMark.Length)..] : "", s.Price, now is { Agreed: true } ? now.Average : null,
                cheapest, now?.Listings ?? 0, s.Sales, s.Pieces, perDay, (now?.Listings ?? 0) / perDay, suggest, s.Last);
        }).OrderByDescending(r => r.Turnover)];
    }
}
