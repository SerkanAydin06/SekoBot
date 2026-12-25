using System.Text.Json;
using SekoBot.Config;

namespace SekoBot.Bot;

/// <summary>What the user set for an item of a character in "Satış listesi"; what is null goes by the suggestion.</summary>
internal sealed record SellChoice
{
    public string Who { get; init; } = "";
    public int Vnum { get; init; }
    public string Bonuses { get; init; } = "";
    /// <summary>A piece's price.</summary>
    public long? Price { get; init; }
    /// <summary>How many to put up now.</summary>
    public int? Count { get; init; }
    /// <summary>Not to be sold.</summary>
    public bool Out { get; init; }

    public bool Same(SellChoice other) => Who == other.Who && Vnum == other.Vnum && Bonuses == other.Bonuses;
    /// <summary>Nothing set: not worth keeping.</summary>
    public bool Empty => Price == null && Count == null && !Out;
}

/// <summary>
/// The list to put up in the market, character by character: how many of each now and at what price. Much of one thing at once
/// only undercuts itself, so no more is suggested than the market takes in <see cref="DaysAhead"/> days, shared between the
/// characters that hold it. The user's own prices, counts and "don't sell" win (tum-gunlukler\satis-listesi.json).
/// </summary>
internal static class SellPlan
{
    public const string FileName = "satis-listesi.json";
    internal const double DaysAhead = 2;
    /// <summary>At once of something whose sales weren't seen often enough to say.</summary>
    internal const int Unknown = 5;

    /// <summary>Of what the market takes, what is counted on for our shops: others sell the same thing.</summary>
    internal const double Ours = 0.5;

    /// <summary>The sales of one thing in the last week (a stack of hundreds gone at once counts as three usual ones: often
    /// taken back, not sold).</summary>
    /// <param name="Usual">The size of the stacks it sells in.</param>
    internal sealed record Pace((double Price, int Count)[] Sales, double Days, int Usual)
    {
        /// <summary>Pieces a day we may sell at <paramref name="price"/>: of those that went at about it or more.</summary>
        public double PerDay(double price) => Sales.Where(s => s.Price >= price * 0.95).Sum(s => s.Count) / Days * Ours;
    }

    internal static Dictionary<string, Pace> Paces(IReadOnlyList<MarketSale> sales, Func<string, bool> own, DateTime now)
    {
        var sold = sales.Where(s => s.Kind == MarketSale.Sold && s.At > now.AddDays(-7)).ToList();
        if (sold.Count == 0)
            return [];
        double days = Math.Max(1, (now - sold.Min(s => s.At)).TotalDays);
        var cleared = Flips.ClearedOut(sold);
        return sold.Where(s => !own(s.Seller) && !cleared.Contains((s.Seller, s.At))).GroupBy(s => s.Key, MarketBook.NameComparer).Where(g => g.Count() >= 3).ToDictionary(g => g.Key, g =>
        {
            int usual = Math.Max(1, g.Select(s => s.Count).Order().ElementAt(g.Count() / 2));
            return new Pace([.. g.Select(s => (s.Price, Math.Min(s.Count, 3 * usual)))], days, usual);
        }, MarketBook.NameComparer);
    }

    /// <param name="Put">How many to put up now.</param>
    /// <param name="Price">A piece's price; <paramref name="Suggest"/>: what the market says.</param>
    /// <param name="Cheapest">The cheapest one standing in the market (null: none, or not known).</param>
    /// <param name="PerDay">Pieces a day we may sell at that price; null: not known.</param>
    /// <param name="Usual">The size of the stacks it sells in.</param>
    /// <param name="Days">Days until all that every character has of it is sold.</param>
    internal sealed record Row(string Who, string Name, string Bonuses, int Vnum, int Have, int Put, double Price, double Suggest, int SuggestPut, bool Sure,
        double? Cheapest, double? PerDay, int? Usual, double? Days, SellChoice? Choice)
    {
        public bool Out => Choice?.Out == true;
        public double Now => Out ? 0 : Price * Put;
        public double All => Out ? 0 : Price * Have;
    }

    public static List<Row> Of(IEnumerable<Wealth.Holder> holders, IEnumerable<SellList.Row> sell, IReadOnlyDictionary<string, Pace> pace,
        IReadOnlyDictionary<string, ItemStats> stats, IReadOnlyList<SellChoice> choices)
    {
        var held = holders.SelectMany(h => h.Lines.Where(l => !l.Worn).Select(l => (h.Name, Of: l))).ToLookup(l => (l.Of.Vnum, l.Of.Bonuses));
        var rows = new List<Row>();
        foreach (var item in sell)
        {
            string key = MarketPrice.Key(item.Name, item.Bonuses);
            var sold = pace.GetValueOrDefault(key);
            double? perDay = sold?.PerDay(item.Price) is > 0 and double s ? s : null;
            var who = held[(item.Vnum, item.Bonuses)].GroupBy(l => l.Name).Select(g => (Name: g.Key, Have: g.Sum(l => l.Of.Count))).OrderByDescending(w => w.Have).ToList();
            int all = who.Sum(w => w.Have);
            var puts = Share([.. who.Select(w => w.Have)], perDay is double d ? Math.Max(1, (int)Math.Round(d * DaysAhead)) : Unknown);
            for (int i = 0; i < who.Count; i++)
            {
                var choice = choices.FirstOrDefault(c => c.Who == who[i].Name && c.Vnum == item.Vnum && c.Bonuses == item.Bonuses);
                rows.Add(new Row(who[i].Name, item.Name, item.Bonuses, item.Vnum, who[i].Have, Math.Min(who[i].Have, choice?.Count ?? puts[i]), choice?.Price ?? Math.Round(item.Price),
                    Math.Round(item.Price), puts[i], item.Sure, stats.GetValueOrDefault(key)?.Min, perDay, sold?.Usual, perDay is > 0 and double a ? all / a : null, choice));
            }
        }
        return [.. rows.OrderBy(r => r.Out).ThenByDescending(r => r.All)];
    }

    /// <summary><paramref name="room"/> pieces shared out by what each has (nobody more than that).</summary>
    internal static int[] Share(int[] have, int room)
    {
        long all = have.Sum(h => (long)h);
        if (all <= room)
            return [.. have];
        int[] puts = [.. have.Select(h => (int)(h * (long)room / all))];
        // What the rounding left: to those with the most still in the bag.
        for (int left = room - puts.Sum(); left > 0; left--)
        {
            int most = Enumerable.Range(0, have.Length).MaxBy(i => have[i] - puts[i]);
            puts[most]++;
        }
        return puts;
    }

    public static List<SellChoice> Load(string folder)
    {
        try
        {
            string path = Path.Combine(folder, FileName);
            return File.Exists(path) ? JsonSerializer.Deserialize<List<SellChoice>>(File.ReadAllText(path)) ?? [] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    public static void Set(string folder, SellChoice choice) => SharedFile.Update<List<SellChoice>>(Path.Combine(folder, FileName), all =>
    {
        all.RemoveAll(choice.Same);
        if (!choice.Empty)
            all.Add(choice);
    });
}
