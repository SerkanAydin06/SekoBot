namespace SekoBot.Bot;

/// <summary>
/// Buy cheap, sell at what it really goes for (the user 2026-12-24): items for sale far under the price they were seen to
/// sell at, no more of them than the market takes in <see cref="Days"/> days. The price is a careful one: a quarter of the
/// real sales were cheaper. Tried on the week's record: prices found from the first days held in the days after for 87 % of
/// the items (the middle price: 59 %).
/// </summary>
internal static class Flips
{
    internal const int LeastSales = 8, LeastSellers = 4, Days = 2;
    /// <summary>Only listings under this share of the price: the rest isn't worth the walk and the risk.</summary>
    internal const double Under = 0.7;
    /// <summary>What is counted on when selling: a little under the price.</summary>
    internal const double SellAt = 0.95;
    /// <summary>So many items gone from a shop between two readings: its owner cleared it, they weren't sold.</summary>
    internal const int Cleared = 10;
    internal const double LeastProfit = 20_000;
    /// <summary>Read longer ago than this: likely gone.</summary>
    internal static readonly TimeSpan Stale = TimeSpan.FromHours(24);

    /// <param name="Price">What a piece is likely to sell for.</param>
    /// <param name="PerDay">Pieces a day seen to sell at about that price or more.</param>
    /// <param name="Buy">The listings to buy, the cheapest first.</param>
    /// <param name="Left">Other cheap listings that stay (they sell against us).</param>
    internal sealed record Row(string Name, int Vnum, double Price, double PerDay, int Sales, List<MarketListing> Buy, int Left)
    {
        public int Pieces => Buy.Sum(l => l.Count);
        public double Cost => Buy.Sum(l => (double)l.Price);
        public double Profit => Pieces * Price * SellAt - Cost;
        /// <summary>Days until all of them are sold at that pace.</summary>
        public double SellDays => PerDay > 0 ? Pieces / PerDay : 0;
    }

    /// <summary>What an item goes for: the careful price, pieces a day at about it or more, the sales it is from.</summary>
    internal sealed record Going(double Price, double PerDay, int Sales);

    /// <summary>What buying a listing would bring; null: not cheap enough, or more than the market takes.</summary>
    internal static double? Gain(Going going, double unitPrice, int count) =>
        unitPrice < going.Price * Under && count <= going.PerDay * Days ? (going.Price * SellAt - unitPrice) * count : null;

    /// <summary>The shops emptied by their owner (see <see cref="Cleared"/>).</summary>
    internal static HashSet<(string Seller, DateTime At)> ClearedOut(IEnumerable<MarketSale> sales) =>
        [.. sales.Where(s => s.Kind == MarketSale.Sold).GroupBy(s => (s.Seller, s.At)).Where(g => g.Count() >= Cleared).Select(g => g.Key)];

    /// <summary>What the items without bonuses (with them two are hardly ever the same) went for in the last week.</summary>
    internal static Dictionary<string, Going> Prices(IReadOnlyList<MarketSale> sales, Func<string, bool> own, DateTime now)
    {
        var sold = sales.Where(s => s.Kind == MarketSale.Sold && s.At > now.AddDays(-7)).ToList();
        if (sold.Count == 0)
            return [];
        double days = Math.Max(1, (now - sold.Min(s => s.At)).TotalDays);
        var cleared = ClearedOut(sold);
        return sold.Where(s => s.Bonuses.Length == 0 && !own(s.Seller) && !cleared.Contains((s.Seller, s.At)) && BotEngine.PricedByName(s.Name))
            .GroupBy(s => s.Name, MarketBook.NameComparer)
            .Where(g => g.Count() >= LeastSales && g.Select(s => s.Seller).Distinct().Count() >= LeastSellers)
            .ToDictionary(g => g.Key, g =>
            {
                double price = g.Select(s => s.Price).Order().ElementAt(g.Count() / 4);
                // A stack of thousands gone at once doesn't make thousands a day.
                int usual = g.Select(s => s.Count).Order().ElementAt(g.Count() / 2);
                return new Going(price, g.Where(s => s.Price >= price * SellAt).Sum(s => Math.Min(s.Count, 3 * usual)) / days, g.Count());
            }, MarketBook.NameComparer);
    }

    /// <summary>The items worth it, the most profit first.</summary>
    /// <param name="own">The user's own shops: not bought from.</param>
    /// <param name="junk">Items the user throws away.</param>
    public static List<Row> Of(IReadOnlyList<MarketListing> all, IReadOnlyList<MarketSale> sales, Func<string, bool> own, Func<string, bool> junk, DateTime now)
    {
        var prices = Prices(sales, own, now);
        var rows = new List<Row>();
        foreach (var group in all.Where(l => l.Bonuses.Length == 0 && l.Price > 0 && now - l.Seen < Stale && !own(l.Owner)).GroupBy(l => l.Name, MarketBook.NameComparer))
        {
            if (!prices.TryGetValue(group.Key, out var going) || junk(group.Key))
                continue;
            double price = going.Price, room = going.PerDay * Days;
            var buy = new List<MarketListing>();
            int left = 0;
            foreach (var l in group.OrderBy(l => l.UnitPrice).TakeWhile(l => l.UnitPrice < price * Under))
                if (l.Count <= room)
                {
                    buy.Add(l);
                    room -= l.Count;
                }
                else
                    left++;
            var row = new Row(group.Key, group.First().Vnum, price, going.PerDay, going.Sales, buy, left);
            if (buy.Count > 0 && row.Profit >= LeastProfit)
                rows.Add(row);
        }
        return [.. rows.OrderByDescending(r => r.Profit)];
    }

    /// <summary>What to buy with so much yang: the listings that bring the most for each yang first.</summary>
    public static List<Row> Within(IReadOnlyList<Row> rows, double budget)
    {
        if (budget <= 0)
            return [.. rows];
        var taken = new HashSet<MarketListing>(ReferenceEqualityComparer.Instance);
        foreach (var (l, _) in rows.SelectMany(r => r.Buy.Select(l => (l, Gain: r.Price / l.UnitPrice))).OrderByDescending(x => x.Gain))
            if (l.Price <= budget)
            {
                taken.Add(l);
                budget -= l.Price;
            }
        return [.. rows.Select(r => r with { Buy = [.. r.Buy.Where(taken.Contains)], Left = r.Left + r.Buy.Count(l => !taken.Contains(l)) })
            .Where(r => r.Buy.Count > 0).OrderByDescending(r => r.Profit)];
    }
}
