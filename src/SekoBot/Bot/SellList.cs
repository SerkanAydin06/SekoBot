using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>What the characters carry that the market pays for: at what price to put it up, how fast it goes, and what of it
/// would go to the shop NPC for much less.</summary>
internal static class SellList
{
    /// <param name="Who">Who carries it ("Ali 3, Veli 2"), or how often it dropped.</param>
    /// <param name="Price">A piece's price to put it up at.</param>
    /// <param name="PerDay">Sales a day seen in the market (null: too few to say).</param>
    /// <param name="Days">Days until what stands there now is sold at that pace.</param>
    /// <param name="Npc">What the shop NPC pays.</param>
    /// <param name="BotSells">The bot sells such ones to the NPC by itself.</param>
    internal sealed record Row(string Name, string Bonuses, int Vnum, int Count, string Who, double Price, bool Sure, double? PerDay, double? Days, long Npc, bool BotSells)
    {
        public double Worth => Price * Count;
        /// <summary>Yang more than the NPC gives.</summary>
        public double More => (Price - Npc) * Count;
    }

    /// <summary>Under this altogether it isn't worth a place in the shop.</summary>
    internal const double WorthIt = 10_000;
    /// <summary>The market must pay this many times the NPC's price.</summary>
    internal const double Better = 1.5;

    /// <param name="npc">Whether the bot sells an item to the NPC.</param>
    public static List<Row> Of(IEnumerable<Wealth.Holder> holders, IReadOnlyDictionary<string, SaleGuide.Row> pace, IReadOnlyDictionary<string, ItemStats> stats, Func<int, bool> npc)
    {
        var lots = holders.SelectMany(h => h.Lines.Where(l => !l.Worn && l.From is Wealth.From.Sold or Wealth.From.Asked or Wealth.From.Estimate).Select(l => (Who: h.Name, Of: l)));
        var rows = new List<Row>();
        foreach (var g in lots.GroupBy(l => (l.Of.Vnum, l.Of.Bonuses)))
        {
            var first = g.First().Of;
            string key = MarketPrice.Key(first.Name, first.Bonuses);
            var speed = pace.GetValueOrDefault(key);
            string who = string.Join(", ", g.GroupBy(l => l.Who).Select(w => (Name: w.Key, Count: w.Sum(l => l.Of.Count))).OrderByDescending(w => w.Count).Select(w => w.Count > 1 ? $"{w.Name} {w.Count}" : w.Name));
            var row = new Row(first.Name, first.Bonuses, first.Vnum, g.Sum(l => l.Of.Count), who, Suggest(first.Price, speed, stats.GetValueOrDefault(key), first.From),
                first.From != Wealth.From.Estimate, speed?.PerDay, speed?.Days, ItemBook.Get(first.Vnum)?.Sell ?? 0, first.Bonuses.Length == 0 && npc(first.Vnum));
            if (row.Worth >= WorthIt && row.Price >= row.Npc * Better)
                rows.Add(row);
        }
        return [.. rows.OrderByDescending(r => r.Worth)];
    }

    /// <summary>Just under the cheapest where that is a sane price, else what it goes for.</summary>
    private static double Suggest(double price, SaleGuide.Row? speed, ItemStats? now, Wealth.From from) =>
        speed?.Suggest ?? (from != Wealth.From.Estimate && now is { Min: var least } && least >= price * 0.6 && least <= price * 1.4 ? Math.Max(1, least - 1) : price);

    /// <summary>What dropped so far, goes to the NPC, and really sold for more in the market.</summary>
    /// <param name="dropped">How often each item dropped.</param>
    public static List<Row> ToNpc(IReadOnlyDictionary<int, int> dropped, IReadOnlyDictionary<string, SaleGuide.Row> pace, Func<int, bool> npc) =>
        [.. dropped.Where(d => npc(d.Key)).Select(d => (d.Key, Times: d.Value, Item: ItemBook.Get(d.Key))).Where(d => d.Item != null)
            .Select(d => (d.Key, d.Times, Item: d.Item!, Speed: pace.GetValueOrDefault(d.Item!.Name))).Where(d => d.Speed != null && d.Speed.Suggest >= d.Item.Sell * Better)
            .Select(d => new Row(d.Item.Name, "", d.Key, d.Times, $"{d.Times} kez düştü", d.Speed!.Suggest, true, d.Speed.PerDay, d.Speed.Days, d.Item.Sell, true))
            .OrderByDescending(r => r.More)];
}
