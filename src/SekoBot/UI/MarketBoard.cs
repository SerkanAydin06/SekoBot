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
    IReadOnlyList<MarketBoard.Mover> Down, IReadOnlyList<MarketBoard.Mover> Up,
    IReadOnlyList<MarketBoard.Shop>? Recent = null, IReadOnlyList<MarketBoard.Hot>? Popular = null, bool DealsOn = true, int DealPercent = 40,
    IReadOnlyList<MarketBoard.SoldNow>? Sold = null, IReadOnlyList<MarketSale>? Changes = null, IReadOnlyList<MarketBoard.Seller>? Sellers = null,
    IReadOnlyList<MarketBoard.BagLine>? Bag = null)
{
    /// <summary>An item's real sales (a week): the middle price it sold at, against the asking price now; pieces, sales.</summary>
    internal sealed record SoldNow(string Name, double Real, double Asked, int Pieces, int Sales, DateTime Last);

    /// <summary>A seller: their items with a sure price, how many of them at least 20 % under it and by how much on average,
    /// and the price cuts / sales seen in a day.</summary>
    internal sealed record Seller(string Owner, int Level, int Items, int Cheap, double Off, int Downs, int Sold);

    /// <summary>A kind of item in the character's bag: how many, the market price a piece (≈: estimated from its bonuses),
    /// the cheapest one for sale now and its seller.</summary>
    internal sealed record BagLine(string Name, int Count, double? Price, bool Estimated, double? Cheapest, string CheapSeller)
    {
        /// <summary>What the stack is worth at the market price.</summary>
        public double Worth => (Price ?? 0) * Count;
        /// <summary>A price to put it up at: a yang under the cheapest for sale; the market price with none for sale.</summary>
        public double? Suggest => Cheapest is double c ? Math.Max(1, c - 1) : Price;
    }

    /// <summary>The share under its price a listing must be at least to count as cheap for <see cref="Sellers"/>.</summary>
    internal const double CheapShare = 0.2;

    /// <summary>
    /// The sellers, the cheapest first: per shop its items with a sure market price, those at least 20 % under it and by
    /// how much (on average); with the price cuts and sales of the last day. Sellers with nothing cheap and no cut left out.
    /// </summary>
    internal static List<Seller> SellersOf(IEnumerable<(string Owner, int Level, List<MarketBook.Item> Items)> shops,
        IReadOnlyDictionary<string, ItemStats> stats, IReadOnlyDictionary<string, (int Down, int Up, int Sold)> changes, int count = 40)
    {
        var list = new List<Seller>();
        foreach (var (owner, level, items) in shops)
        {
            int priced = 0, cheap = 0;
            double off = 0;
            foreach (var i in items)
            {
                if (!BotEngine.PricedByName(i.Name) || !stats.TryGetValue(MarketPrice.Key(i.Name, i.Bonuses), out var s) || !s.Sure || s.Average <= 0)
                    continue;
                priced++;
                double under = 1 - i.UnitPrice / s.Average;
                if (under >= CheapShare)
                {
                    cheap++;
                    off += under;
                }
            }
            var (downs, _, sold) = changes.TryGetValue(owner, out var c) ? c : default;
            if (cheap > 0 || downs > 0)
                list.Add(new Seller(owner, level, priced, cheap, cheap > 0 ? off / cheap : 0, downs, sold));
        }
        return [.. list.OrderByDescending(s => s.Cheap).ThenByDescending(s => s.Off).ThenByDescending(s => s.Downs).Take(count)];
    }

    /// <summary>The real sales against the asking prices now (most sales first).</summary>
    internal static List<SoldNow> SoldOf(IEnumerable<MarketSales.SoldItem> sold, IReadOnlyDictionary<string, ItemStats> stats, int count = 40) =>
        [.. sold.Take(count).Select(s => new SoldNow(s.Key, s.Price, stats.TryGetValue(s.Key, out var st) && st.Average > 0 ? st.Average : 0, s.Pieces, s.Sales, s.Last))];

    /// <summary>
    /// The bag against the market: each kind of item once (stacks added up), its market price a piece (its own group's,
    /// else what it is worth at least, else the estimate from its bonuses), the cheapest one for sale now; the worth most first.
    /// </summary>
    internal static List<BagLine> BagOf(IEnumerable<(string Name, string Bonuses, int Count)> bag, IReadOnlyDictionary<string, ItemStats> stats,
        Func<string, string, (double Price, string Seller)?> cheapest) =>
        [.. bag.GroupBy(b => MarketPrice.Key(b.Name, b.Bonuses), MarketBook.NameComparer)
            .Select(g =>
            {
                var (name, bonuses, _) = g.First();
                int count = g.Sum(b => b.Count);
                double? price = null;
                bool estimated = false;
                if (BotEngine.PricedByName(name) && stats.TryGetValue(g.Key, out var s))
                {
                    if (s.Comparable is { Average: > 0 } c)
                        price = c.Average;
                    else if (s.Estimate > 0)
                        (price, estimated) = (s.Estimate, true);
                }
                // Not priced by its name (a skill book: which skill isn't known in the bag): nothing to compare.
                var low = BotEngine.PricedByName(name) ? cheapest(name, bonuses) : null;
                return new BagLine(bonuses.Length > 0 ? $"{name} ✦ {bonuses}" : name, count, price, estimated, low?.Price, low?.Seller ?? "");
            })
            .OrderByDescending(b => b.Worth).ThenBy(b => b.Name, StringComparer.CurrentCulture)];

    /// <summary>A shop read in the watch: who, their level, how many items, the dearest one and the deals found in it.</summary>
    internal sealed record Shop(DateTime At, string Owner, int Level, int Items, string Dearest, long DearestPrice, int Deals);

    /// <summary>An item many sell: its market price, the usual range and how many sellers.</summary>
    internal sealed record Hot(string Name, int Sellers, double Price, double Low, double High, double[]? Curve = null);

    /// <summary>A find in its parts (see <see cref="DealOf"/>); Off empty for a wanted item.</summary>
    internal sealed record Deal(string Name, string Bonuses, string Price, string Usual, string Off, string Count, string Seller, bool Poorer, bool Wanted);

    /// <summary>The items most sellers have (plain ones, with a sure price): what the market is worth now.</summary>
    internal static List<Hot> Hottest(IEnumerable<ItemStats> stats, int count = 30) =>
        [.. stats.Where(s => s.Sure && !s.Name.Contains(MarketPrice.BonusMark, StringComparison.Ordinal) && s.Average > 0)
            .OrderByDescending(s => s.Sellers > 0 ? s.Sellers : s.Shops).ThenBy(s => s.Name, StringComparer.CurrentCulture).Take(count)
            .Select(s => new Hot(s.Name, s.Sellers > 0 ? s.Sellers : s.Shops, s.Average, s.Low, s.High))];

    /// <summary>
    /// A find told as one deal ("💎 Kelepir: Kurt Postu — tanesi 20.000 yang (piyasa 50.000, 33 satıcıya göre, %60 ucuz),
    /// 5 adet, satıcı Ali.") or a wanted item ("🎯 Pazarda bulundu: … — tanesi 4,5 milyon yang, satıcı Ahmet.") in its
    /// parts; null: told some other way.
    /// </summary>
    internal static Deal? DealOf(string text)
    {
        var m = System.Text.RegularExpressions.Regex.Match(text,
            @"^💎 Kelepir: (?<name>.+?) — tanesi (?<p>.+?) yang \((?<kind>piyasa|daha zayıf efsunluları) (?<u>.+?), \d+ satıcıya göre, (?<off>%\d+) ucuz\)(?:, (?<c>\d+) adet)?, satıcı (?<s>.+?)\.?$");
        bool wanted = false;
        if (!m.Success)
        {
            m = System.Text.RegularExpressions.Regex.Match(text, @"^🎯 Pazarda bulundu: (?<name>.+?) — tanesi (?<p>.+?) yang, satıcı (?<s>.+?)\.?$");
            if (!m.Success)
                return null;
            wanted = true;
        }
        string name = m.Groups["name"].Value, bonuses = "";
        int open = name.LastIndexOf(" (", StringComparison.Ordinal);
        if (open > 0 && name.EndsWith(')'))
        {
            bonuses = name[(open + 2)..^1];
            name = name[..open];
        }
        return new Deal(name, bonuses, m.Groups["p"].Value, m.Groups["u"].Value, m.Groups["off"].Value, m.Groups["c"].Value,
            m.Groups["s"].Value, m.Groups["kind"].Value.StartsWith("daha", StringComparison.Ordinal), wanted);
    }

    /// <summary>A wanted item: the price asked for, the cheapest piece now (null: none for sale) and its seller.</summary>
    internal sealed record Want(string Name, long Target, double? Cheapest, string Seller)
    {
        /// <summary>For sale at the price asked for (or no price given).</summary>
        public bool Hit => Cheapest is double c && (Target <= 0 || c <= Target);
        /// <summary>How much dearer than asked (0.12 = 12 %); null without a price or a sale.</summary>
        public double? Over => Cheapest is double c && Target > 0 ? c / Target - 1 : null;
    }

    internal sealed record Find(DateTime At, string Text, bool Deal);
    internal sealed record Mover(string Name, double Change, double Price, double[]? Curve = null);

    /// <summary>The round's share done (0..1); null before the first shop count.</summary>
    public double? Progress => RoundRead + RoundLeft > 0 ? (double)RoundRead / (RoundRead + RoundLeft) : null;

    /// <summary>Shops read a minute: only once a few minutes and shops are in (else a wild guess).</summary>
    internal static double Pace(int read, TimeSpan time) => time.TotalMinutes >= 1 && read >= 3 ? read / time.TotalMinutes : 0;

    /// <summary>The time the shops left take at that pace.</summary>
    internal static TimeSpan? Eta(int left, double perMinute) => perMinute > 0 && left > 0 ? TimeSpan.FromMinutes(left / perMinute) : null;

    /// <summary>The wanted items against the list: the cheapest piece of each, those for sale at their price first.</summary>
    internal static List<Want> Wants(IEnumerable<MarketWant> wanted, Func<MarketWant, MarketListing?> cheapest) =>
        [.. wanted.Where(w => w.Name.Trim().Length > 0)
            .Select(w => cheapest(w) is { } l ? new Want(w.Label(), w.MaxPrice, l.UnitPrice, l.Owner) : new Want(w.Label(), w.MaxPrice, null, ""))
            .OrderByDescending(w => w.Hit).ThenBy(w => w.Over ?? double.MaxValue)];

    /// <summary>
    /// The prices moving most over about a week: the <paramref name="count"/> falling and rising most, among items sold
    /// often enough to say so (one listing more or less is no move) and by at least 5 %, and whose sellers agree on a price.
    /// </summary>
    internal static (List<Mover> Down, List<Mover> Up) Movers(IEnumerable<ItemStats> stats, Func<string, double?> trend, int count = 10, int minListings = 3)
    {
        var moves = stats.Where(s => s.Listings >= minListings && s.Agreed)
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
        var off = System.Text.RegularExpressions.Regex.Match(text, @"(%\d+) ucuz");
        var seller = System.Text.RegularExpressions.Regex.Match(text, @"satıcı ([^.,]+)");
        return string.Join(" · ", new[] { name, price.Success ? price.Groups[1].Value : "", off.Success ? off.Groups[1].Value : "", seller.Success ? seller.Groups[1].Value : "" }.Where(x => x.Length > 0));
    }

    /// <summary>A find as a panel row: what and from whom on the left ("Kurt Postu · Ali"), the price and how much
    /// under the market on the right ("20.000 · %60"), so a long name with its bonuses never cuts the price.</summary>
    internal static (string Left, string Right) FindRow(string text)
    {
        var parts = FindShort(text).Split(" · ");
        if (parts.Length < 2)
            return (parts[0], "");
        bool off = parts.Length > 2 && parts[2].StartsWith('%');
        string seller = parts.Length > (off ? 3 : 2) ? parts[^1] : "";
        return (seller.Length > 0 ? $"{parts[0]} · {seller}" : parts[0], off ? $"{parts[1]} · {parts[2]}" : parts[1]);
    }

    /// <summary>A shop's several deals ("💎 Ali dükkanında 3 kelepir: • A — … • B — …") as one find each, the way a
    /// single deal is told ("💎 Kelepir: A — …, satıcı Ali."); any other find as it is.</summary>
    internal static IEnumerable<string> EachFind(string text)
    {
        var many = System.Text.RegularExpressions.Regex.Match(text, @"^💎 (.+?) dükkanında \d+ kelepir:\s*•\s*(.+)$", System.Text.RegularExpressions.RegexOptions.Singleline);
        if (!many.Success)
            return [text];
        string owner = many.Groups[1].Value;
        return System.Text.RegularExpressions.Regex.Split(many.Groups[2].Value, @"\s*•\s*")
            .Where(p => p.Length > 0).Select(p => $"💎 Kelepir: {p.Trim()}, satıcı {owner}.");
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
