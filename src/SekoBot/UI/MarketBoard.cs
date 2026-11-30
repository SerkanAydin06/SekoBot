using SekoBot.Bot;
using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>
/// The market watch at a glance (the user: "pazar modunda durum kısmı çok daha detaylı, pro"): where the round is and
/// when it ends, the wanted items against the market now, the latest finds, the prices moving most and how fresh the
/// list is. Built from the engine's numbers and the market list; drawn by the side panel and the status card.
/// </summary>
internal sealed record MarketBoard(
    bool Running, bool Watching, int Round, int RoundRead, int RoundLeft, int RoundGone, int NewWaiting,
    TimeSpan RoundTime, double PerMinute, TimeSpan? RoundEta, TimeSpan? NextRoundIn, string LastShop,
    int TotalRead, int Deals, int WantedHits, int Shops, int Items, int OnMap, int NeverRead, TimeSpan? Oldest,
    IReadOnlyList<MarketBoard.Want> Wanted, IReadOnlyList<MarketBoard.Find> Finds,
    IReadOnlyList<MarketBoard.Mover> Down, IReadOnlyList<MarketBoard.Mover> Up)
{
    /// <summary>A wanted item: the price asked for, the cheapest piece now (null: none for sale) and its seller.</summary>
    internal sealed record Want(string Name, long Target, double? Cheapest, string Seller)
    {
        /// <summary>For sale at the price asked for (or no price given).</summary>
        public bool Hit => Cheapest is double c && (Target <= 0 || c <= Target);
        /// <summary>How much dearer than asked (0.12 = 12 %); null without a price or a sale.</summary>
        public double? Over => Cheapest is double c && Target > 0 ? c / Target - 1 : null;
    }

    internal sealed record Find(DateTime At, string Text, bool Deal);
    internal sealed record Mover(string Name, double Change, double Price);

    /// <summary>The round's share done (0..1); null before the first shop count.</summary>
    public double? Progress => RoundRead + RoundLeft > 0 ? (double)RoundRead / (RoundRead + RoundLeft) : null;

    /// <summary>Shops read a minute: only once a few minutes and shops are in (else a wild guess).</summary>
    internal static double Pace(int read, TimeSpan time) => time.TotalMinutes >= 1 && read >= 3 ? read / time.TotalMinutes : 0;

    /// <summary>The time the shops left take at that pace.</summary>
    internal static TimeSpan? Eta(int left, double perMinute) => perMinute > 0 && left > 0 ? TimeSpan.FromMinutes(left / perMinute) : null;

    /// <summary>The wanted items against the list: the cheapest piece of each, those for sale at their price first.</summary>
    internal static List<Want> Wants(IEnumerable<MarketWant> wanted, Func<string, MarketListing?> cheapest) =>
        [.. wanted.Where(w => w.Name.Trim().Length > 0)
            .Select(w => cheapest(w.Name.Trim()) is { } l ? new Want(w.Name.Trim(), w.MaxPrice, l.UnitPrice, l.Owner) : new Want(w.Name.Trim(), w.MaxPrice, null, ""))
            .OrderByDescending(w => w.Hit).ThenBy(w => w.Over ?? double.MaxValue)];

    /// <summary>
    /// The prices moving most over about a week: the <paramref name="count"/> falling and rising most, among items sold
    /// often enough to say so (one listing more or less is no move) and by at least 5 %.
    /// </summary>
    internal static (List<Mover> Down, List<Mover> Up) Movers(IEnumerable<ItemStats> stats, Func<string, double?> trend, int count = 3, int minListings = 3)
    {
        var moves = stats.Where(s => s.Listings >= minListings)
            .Select(s => trend(s.Name) is double t && Math.Abs(t) >= 0.05 ? new Mover(s.Name, t, s.Average) : null)
            .OfType<Mover>().ToList();
        return ([.. moves.Where(m => m.Change < 0).OrderBy(m => m.Change).Take(count)],
                [.. moves.Where(m => m.Change > 0).OrderByDescending(m => m.Change).Take(count)]);
    }

    /// <summary>
    /// A find in a few words: "💎 Kelepir: Mavi Çelik Zırh +7 — tanesi 1,2 milyon yang (…), satıcı Ali." →
    /// "Mavi Çelik Zırh +7 · 1,2 milyon · Ali" (its kind is the colour); a shop with several deals keeps its first line.
    /// </summary>
    internal static string FindShort(string text)
    {
        foreach (var lead in new[] { "💎 Kelepir: ", "🎯 Pazarda bulundu: ", "💎 ", "🎯 " })
            if (text.StartsWith(lead, StringComparison.Ordinal))
            {
                text = text[lead.Length..];
                break;
            }
        int dash = text.IndexOf(" — ", StringComparison.Ordinal);
        if (dash < 0)
            return text;
        string name = text[..dash];
        var price = System.Text.RegularExpressions.Regex.Match(text, @"tanesi (.+?) yang");
        var seller = System.Text.RegularExpressions.Regex.Match(text, @"satıcı ([^.,]+)");
        return string.Join(" · ", new[] { name, price.Success ? price.Groups[1].Value : "", seller.Success ? seller.Groups[1].Value : "" }.Where(x => x.Length > 0));
    }

    /// <summary>"12 dk", "1 sa 05 dk".</summary>
    internal static string Span(TimeSpan t) => t.TotalMinutes < 1 ? $"{Math.Max(0, t.TotalSeconds):0} sn"
        : t.TotalHours < 1 ? $"{t.TotalMinutes:0} dk" : $"{(int)t.TotalHours} sa {t.Minutes:00} dk";

    /// <summary>A price short: "4,5m", "350k", "12b" (milyar), as the panel has little room.</summary>
    internal static string Short(double yang) => yang switch
    {
        >= 1_000_000_000 => (yang / 1_000_000_000).ToString("0.##", Tr) + "b",
        >= 1_000_000 => (yang / 1_000_000).ToString("0.##", Tr) + "m",
        >= 1_000 => (yang / 1_000).ToString("0.#", Tr) + "k",
        _ => yang.ToString("0", Tr),
    };

    private static readonly System.Globalization.CultureInfo Tr = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
}
