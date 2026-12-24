using System.Text.Json;

namespace SekoBot.Bot;

/// <summary>
/// What the Al-sat page and its messages recommended, looked at again days later: did that many really sell at that price
/// (the user 2026-12-24). Kept <see cref="KeepDays"/> days in pazar/[server]/pazar-firsatlar-[map].json, shared by the pool.
/// </summary>
internal static class FlipCard
{
    internal const int KeepDays = 11, JudgeDays = 3;
    /// <summary>Fewer sales seen in the market in those days: it wasn't watched enough to judge.</summary>
    internal const int LeastSeen = 200;

    /// <param name="Key">Told once: the shop and the sale, or the item and the day.</param>
    internal sealed record Pick(string Key, DateTime At, string Name, double Price, int Pieces, double Cost);

    /// <param name="Judged">Recommendations old enough to look at.</param>
    /// <param name="Held">Of them those whose pieces really sold at about the price.</param>
    /// <param name="First">When the first can be judged (none yet).</param>
    internal sealed record Result(int Judged, int Held, int Waiting, DateTime? First);

    public static string File(string folder, string map) => MarketSales.File(folder, map).Replace("pazar-satislar-", "pazar-firsatlar-");

    /// <summary>Writes down those not written yet; which they were.</summary>
    public static List<Pick> Add(string file, IReadOnlyList<Pick> picks, DateTime now)
    {
        var fresh = new List<Pick>();
        if (picks.Count > 0)
            SharedFile.Update<List<Pick>>(file, list =>
            {
                fresh.Clear();
                list.RemoveAll(p => p.At < now.AddDays(-KeepDays));
                var known = list.Select(p => p.Key).ToHashSet();
                fresh.AddRange(picks.Where(p => known.Add(p.Key)));
                list.AddRange(fresh);
            });
        return fresh;
    }

    public static List<Pick> Load(string file)
    {
        try { return System.IO.File.Exists(file) ? JsonSerializer.Deserialize<List<Pick>>(System.IO.File.ReadAllText(file)) ?? [] : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    public static Result Judge(IReadOnlyList<Pick> picks, IReadOnlyList<MarketSale> sales, DateTime now)
    {
        // One a day for an item: many cheap ones of it aren't many tries.
        var each = picks.GroupBy(p => (p.Name, p.At.Date)).Select(g => g.OrderByDescending(p => p.Pieces).First()).ToList();
        var cleared = Flips.ClearedOut(sales);
        var sold = sales.Where(s => s.Kind == MarketSale.Sold && s.Bonuses.Length == 0 && !cleared.Contains((s.Seller, s.At))).ToLookup(s => s.Name, MarketBook.NameComparer);
        int judged = 0, held = 0;
        foreach (var p in each.Where(p => p.At.AddDays(JudgeDays) <= now))
        {
            bool Then(MarketSale s) => s.At > p.At && s.At <= p.At.AddDays(JudgeDays);
            if (sales.Count(s => s.Kind == MarketSale.Sold && Then(s)) < LeastSeen)
                continue;
            judged++;
            if (sold[p.Name].Where(s => Then(s) && s.Price >= p.Price * Flips.SellAt).Sum(s => s.Count) >= p.Pieces)
                held++;
        }
        var waiting = each.Where(p => p.At.AddDays(JudgeDays) > now).ToList();
        return new Result(judged, held, waiting.Count, waiting.Count > 0 ? waiting.Min(p => p.At).AddDays(JudgeDays) : null);
    }
}
