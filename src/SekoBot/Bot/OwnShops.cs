namespace SekoBot.Bot;

/// <summary>The user's own characters' shops in the market list (the user 2026-12-24): what is still for sale, who sells the
/// same cheaper, what sold.</summary>
internal static class OwnShops
{
    /// <summary>An item in one of the user's shops.</summary>
    /// <param name="Rival">The cheapest piece of the same item, with the same bonuses, somebody else sells (0: nobody).</param>
    /// <param name="Cheaper">How many other sellers ask less.</param>
    /// <param name="Market">The market price (0: too few sellers).</param>
    internal sealed record Item(MarketListing Sale, double Rival, string RivalSeller, int Cheaper, double Market)
    {
        /// <summary>The price a piece that would make it the cheapest; 0: it is, or nobody else sells it.</summary>
        public double Advice => Cheaper > 0 && Rival > 1 ? Math.Floor(Rival) - 1 : 0;
    }

    /// <summary>A shop of the user's that is gone from the market.</summary>
    internal sealed record Gone(int Id, string Owner, int Items, double Worth, DateTime At);

    /// <summary>What is still for sale, those somebody sells cheaper first, then the most worth.</summary>
    internal static List<Item> Of(IReadOnlyList<MarketListing> all, IReadOnlyDictionary<string, ItemStats> stats, Func<string, bool> own)
    {
        var mine = all.Where(l => own(l.Owner)).ToList();
        if (mine.Count == 0)
            return [];
        static string Key(MarketListing l) => MarketPrice.Key(l.Name, l.Bonuses);
        var keys = mine.Select(Key).ToHashSet(MarketBook.NameComparer);
        var others = all.Where(l => !own(l.Owner) && keys.Contains(Key(l))).GroupBy(Key, MarketBook.NameComparer)
            .ToDictionary(g => g.Key, g => g.OrderBy(l => l.UnitPrice).ToList(), MarketBook.NameComparer);
        return [.. mine.Select(l =>
            {
                // A skill book whose skill isn't known shares its name with every other: nothing to compare with.
                var rivals = BotEngine.PricedByName(l.Name) ? others.GetValueOrDefault(Key(l)) ?? [] : [];
                double market = stats.TryGetValue(Key(l), out var s) && s.Agreed ? s.Average : 0;
                return new Item(l, rivals.Count > 0 ? rivals[0].UnitPrice : 0, rivals.Count > 0 ? rivals[0].Owner : "",
                    rivals.Where(r => r.UnitPrice < l.UnitPrice).Select(r => r.Owner).Distinct().Count(), market);
            })
            .OrderByDescending(i => i.Cheaper > 0).ThenByDescending(i => i.Sale.Price)];
    }

    /// <summary>What sold (or was taken back: the market can't tell) from the user's shops, the newest first.</summary>
    internal static List<MarketSale> Sold(IEnumerable<MarketSale> sales, Func<string, bool> own) =>
        [.. sales.Where(s => s.Kind == MarketSale.Sold && own(s.Seller)).OrderByDescending(s => s.At)];

    /// <summary>One message for what sold from one shop between two readings.</summary>
    internal static string Tell(string owner, IReadOnlyList<MarketSale> sold, int left)
    {
        string One(MarketSale s) => $"{s.Name}{(s.Bonuses.Length > 0 ? $" ({s.Bonuses})" : "")}{(s.Count > 1 ? $" × {s.Count}" : "")} — {MarketBook.Yang(s.Price * s.Count)} yang";
        string rest = left > 0 ? $"Dükkânda {left} ürün kaldı." : "Dükkânda ürün kalmadı.";
        return sold.Count == 1
            ? $"💰 Dükkânından satıldı ({owner}): {One(sold[0])}. {rest}"
            : $"💰 Dükkânından {sold.Count} ürün satıldı ({owner}), toplam {MarketBook.Yang(sold.Sum(s => s.Price * s.Count))} yang:\n• {string.Join("\n• ", sold.Take(10).Select(One))}" +
              $"{(sold.Count > 10 ? $"\n• … ve {sold.Count - 10} ürün daha" : "")}\n{rest}";
    }

    internal static string Tell(Gone gone) =>
        $"🏪 {gone.Owner} dükkânın artık pazarda yok; son okunduğunda {gone.Items} ürün, toplam {MarketBook.Yang(gone.Worth)} yang vardı. Hepsi satıldı, süresi doldu ya da kapatıldı.";
}
