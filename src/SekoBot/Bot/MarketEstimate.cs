using System.Text.RegularExpressions;

namespace SekoBot.Bot;

/// <summary>
/// What an item with many bonuses is worth, about. Hardly two sellers have the same five bonuses with the same values
/// (seen: none of 1.026), so there is no market price of the very same item: what each thing adds to the price — the
/// item, its +level, every bonus and its value — is worked out from all such items of the market, and added up for one.
/// Only from items with <see cref="LeastBonuses"/> bonuses on: those with one or two are another market (learnt together,
/// the guesses for five were half as far off again). Seen on 2026-12-17 (Tuva, 1.231 items with five bonuses, each guessed
/// without its own seller's): three of four within 2× of the price asked. Never a "kelepir" by itself: shown as a guess.
/// </summary>
internal sealed partial class MarketEstimate
{
    public const int LeastBonuses = 3;
    /// <summary>Listings needed to learn from; sellers needed of the item itself.</summary>
    internal const int LeastListings = 100, LeastSellers = 3;
    /// <summary>A guess further off than this (either way) says nothing: not given at all.</summary>
    internal const double WorstSpread = 4;
    private const double Ridge = 3, LeastPrice = 1_000, MostPrice = 1_900_000_000;
    private const int Parts = 5, Rounds = 8, Levels = 10, Counts = 8;

    private readonly Dictionary<string, int> _items = new(MarketBook.NameComparer);
    private readonly Dictionary<string, (int Index, double Best)> _kinds = [];
    private double[] _worth = [];

    private int Width => 1 + _items.Count + 2 * _kinds.Count + Levels + Counts;

    /// <summary>Three of four guesses are within this many times the price asked (2 = half to double).</summary>
    public double Spread { get; private set; }

    /// <summary>Learns from a market; null when it has too few such items or they tell nothing.</summary>
    public static MarketEstimate? Learn(IEnumerable<(string Name, string Bonuses, double Price, string Seller)> listings)
    {
        var all = listings.Where(l => l.Bonuses.Length > 0 && l.Price is > LeastPrice and < MostPrice)
            .Select(l => (Item: Split(l.Name), Bonuses: Values(l.Bonuses), l.Price, l.Seller))
            .Where(l => l.Bonuses.Count >= LeastBonuses).ToList();
        var known = all.GroupBy(l => l.Item.Name, MarketBook.NameComparer)
            .Where(g => g.Select(l => l.Seller).Distinct().Count() >= LeastSellers).Select(g => g.Key).ToHashSet(MarketBook.NameComparer);
        all.RemoveAll(l => !known.Contains(l.Item.Name));
        if (all.Count < LeastListings)
            return null;
        var it = new MarketEstimate();
        foreach (var l in all)
        {
            it._items.TryAdd(l.Item.Name, it._items.Count);
            foreach (var (kind, value) in l.Bonuses)
                it._kinds[kind] = it._kinds.TryGetValue(kind, out var k) ? (k.Index, Math.Max(k.Best, Math.Abs(value))) : (it._kinds.Count, Math.Max(1, Math.Abs(value)));
        }
        var rows = all.Select(l => it.Row(l.Item, l.Bonuses)!).ToList();
        var prices = all.Select(l => Math.Log(l.Price)).ToArray();
        // How far off: each part of the sellers guessed from the others.
        var part = all.Select(l => l.Seller).Distinct().Order(StringComparer.Ordinal).Select((s, i) => (s, i)).ToDictionary(x => x.s, x => x.i % Parts);
        var off = new List<double>();
        for (int p = 0; p < Parts; p++)
        {
            var worth = Fit(rows, prices, it.Width, i => part[all[i].Seller] != p);
            for (int i = 0; i < rows.Count; i++)
                if (part[all[i].Seller] == p)
                    off.Add(Math.Abs(Sum(worth, rows[i]) - prices[i]));
        }
        it.Spread = Math.Max(1.2, Math.Exp(MarketPrice.Quantile([.. off.Order()], 0.75)));
        if (it.Spread > WorstSpread)
            return null;
        it._worth = Fit(rows, prices, it.Width, _ => true);
        return it;
    }

    /// <summary>About what it is worth; null with too few bonuses, or an item or a bonus not learnt.</summary>
    public double? Of(string name, string bonuses)
    {
        var values = Values(bonuses);
        return values.Count >= LeastBonuses && Row(Split(name), values) is { } row ? Math.Round(Math.Exp(Sum(_worth, row))) : null;
    }

    /// <summary>The things an item's price is made of: (which, how much of it).</summary>
    private List<(int At, double Much)>? Row((string Name, int Level) item, Dictionary<string, int> bonuses)
    {
        if (!_items.TryGetValue(item.Name, out int at))
            return null;
        int kinds = 1 + _items.Count, levels = kinds + 2 * _kinds.Count;
        var row = new List<(int, double)> { (0, 1), (1 + at, 1), (levels + item.Level, 1), (levels + Levels + Math.Min(Counts - 1, bonuses.Count), 1) };
        foreach (var (kind, value) in bonuses)
        {
            if (!_kinds.TryGetValue(kind, out var k))
                return null;
            // Having it at all, and its value against the best seen, squared: the top values cost far more.
            double share = Math.Clamp(value / k.Best, -1.2, 1.2);
            row.Add((kinds + k.Index, 1));
            row.Add((kinds + _kinds.Count + k.Index, share * Math.Abs(share)));
        }
        return row;
    }

    private static double Sum(double[] worth, List<(int At, double Much)> row) => row.Sum(r => worth[r.At] * r.Much);

    /// <summary>The worths that come nearest to the prices (in logarithms); prices far off count less each round (a parked
    /// price doesn't pull the others), and what was seen seldom stays near nothing.</summary>
    private static double[] Fit(List<List<(int At, double Much)>> rows, double[] prices, int width, Func<int, bool> use)
    {
        var worth = new double[width];
        var weight = Enumerable.Repeat(1.0, rows.Count).ToArray();
        for (int round = 0; round < Rounds; round++)
        {
            var a = new double[width, width];
            var b = new double[width];
            for (int i = 0; i < width; i++)
                a[i, i] = i == 0 ? 1e-6 : Ridge;
            for (int i = 0; i < rows.Count; i++)
                if (use(i))
                    foreach (var (x, much) in rows[i])
                    {
                        b[x] += weight[i] * much * prices[i];
                        foreach (var (y, other) in rows[i])
                            a[x, y] += weight[i] * much * other;
                    }
            worth = Solve(a, b);
            for (int i = 0; i < rows.Count; i++)
                weight[i] = 1 / Math.Max(0.5, Math.Abs(Sum(worth, rows[i]) - prices[i]));
        }
        return worth;
    }

    /// <summary>a·x = b for a symmetric positive a (Cholesky).</summary>
    private static double[] Solve(double[,] a, double[] b)
    {
        int n = b.Length;
        var x = (double[])b.Clone();
        for (int i = 0; i < n; i++)
            for (int j = 0; j <= i; j++)
            {
                double s = a[i, j];
                for (int k = 0; k < j; k++)
                    s -= a[i, k] * a[j, k];
                a[i, j] = i == j ? Math.Sqrt(Math.Max(s, 1e-12)) : s / a[j, j];
            }
        for (int i = 0; i < n; i++)
        {
            for (int k = 0; k < i; k++)
                x[i] -= a[i, k] * x[k];
            x[i] /= a[i, i];
        }
        for (int i = n - 1; i >= 0; i--)
        {
            for (int k = i + 1; k < n; k++)
                x[i] -= a[k, i] * x[k];
            x[i] /= a[i, i];
        }
        return x;
    }

    private static Dictionary<string, int> Values(string bonuses) =>
        MarketPrice.Bonuses(bonuses).GroupBy(b => b.Kind).ToDictionary(g => g.Key, g => g.Sum(b => b.Value));

    private static (string Name, int Level) Split(string name) =>
        Plus().Match(name) is { Success: true } m ? (name[..m.Index], m.Groups[1].Value[0] - '0') : (name, 0);

    [GeneratedRegex(@"\s?\+(\d)$")]
    private static partial Regex Plus();
}
