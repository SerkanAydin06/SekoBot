namespace SekoBot.Bot;

/// <summary>
/// An item's market price that a few odd listings don't move (the user: "normal fiyatı 1m olan eşyayı biri 100m'ye ya
/// da 9999999999'a koydu, ortalama fırlıyor; yer tutmak için dandik eşyayı çok pahalıya koyuyorlar, bot normal fiyatı
/// kelepir sanıyor"):
/// <list type="bullet">
/// <item>each seller counts once, with their cheapest piece (one shop's twenty listings don't make the price);</item>
/// <item>the middle price of the sellers (half cheaper, half dearer), not the average: under half odd listings can't move it;</item>
/// <item>listings over <see cref="ParkFactor"/>× that are "parked" (put up only to hold a stall) and left out — as are
/// those under 1/<see cref="ParkFactor"/>, which stay deals to tell but say nothing of the usual price;</item>
/// <item>the usual range: the middle half of the sellers left (a quarter cheaper, a quarter dearer).</item>
/// </list>
/// Items with bonuses are priced apart from the plain ones and by their kinds of bonus (see <see cref="Key"/>).
/// </summary>
internal static class MarketPrice
{
    /// <summary>Over this many times the middle price: parked; under its this-th part: left out of the price.</summary>
    public const double ParkFactor = 3;

    /// <summary>Sellers needed before a price is "the usual one" (a deal is told against it).</summary>
    public const int SureSellers = 3;

    internal sealed record Result(double Market, double Low, double High, int Sellers, int Parked);

    /// <summary>The price from listings (piece price, seller); null without any.</summary>
    public static Result? Of(IEnumerable<(double Price, string Seller)> listings)
    {
        var all = listings.Where(l => l.Price > 0).ToList();
        if (all.Count == 0)
            return null;
        var perSeller = all.GroupBy(l => l.Seller, StringComparer.OrdinalIgnoreCase).Select(g => g.Min(l => l.Price)).Order().ToList();
        double middle = Median(perSeller);
        var normal = perSeller.Where(p => p <= middle * ParkFactor && p >= middle / ParkFactor).ToList();
        if (normal.Count == 0)
            normal = perSeller;
        int parked = all.Count(l => l.Price > middle * ParkFactor);
        return new Result(Median(normal), Quantile(normal, 0.25), Quantile(normal, 0.75), perSeller.Count, parked);
    }

    /// <summary>The middle of sorted prices (two in the middle: halfway).</summary>
    public static double Median(IReadOnlyList<double> sorted) =>
        sorted.Count == 0 ? 0 : sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;

    /// <summary>The price a share of the way up sorted prices (0.25: a quarter are cheaper).</summary>
    public static double Quantile(IReadOnlyList<double> sorted, double share)
    {
        if (sorted.Count == 0)
            return 0;
        double at = share * (sorted.Count - 1);
        int low = (int)Math.Floor(at), high = (int)Math.Ceiling(at);
        return sorted[low] + (sorted[high] - sorted[low]) * (at - low);
    }

    /// <summary>
    /// The usual price to measure a listing by: the middle of today's price and the last week's days (a day the market
    /// filled with odd prices doesn't move it); today's alone without earlier days.
    /// </summary>
    public static double Usual(double today, IEnumerable<double> earlierDays)
    {
        var days = earlierDays.Where(p => p > 0).Append(today).Where(p => p > 0).Order().ToList();
        return Median(days);
    }

    // ── Price groups: plain items by their name, bonused ones by name and kinds of bonus ──

    /// <summary>
    /// The price group of a listing: a plain item by its name ("Zehir Kılıcı+9" — the +level is in the name); a bonused
    /// one by its name and the kinds of its bonuses, alphabetical ("Tunç Ayakkabı+0 ✦ EXP bonusu"). A +9 with EXP and a
    /// +2 with a poor bonus, or a +5 with EXP and a plain +7, are never in one group.
    /// </summary>
    public static string Key(string name, string bonuses) => bonuses.Length == 0 ? name : name + BonusMark + string.Join(", ", Kinds(bonuses));

    public const string BonusMark = " ✦ ";

    /// <summary>The item's name from a group ("Tunç Ayakkabı+0 ✦ EXP bonusu" → "Tunç Ayakkabı+0").</summary>
    public static string NameOf(string key) => key.IndexOf(BonusMark, StringComparison.Ordinal) is int at and >= 0 ? key[..at] : key;

    /// <summary>"Ortalama zarar +26, Beceri hasarı -13" → (Ortalama zarar, 26), (Beceri hasarı, -13).</summary>
    public static List<(string Kind, int Value)> Bonuses(string bonuses)
    {
        var list = new List<(string, int)>();
        foreach (var part in bonuses.Split(", ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int space = part.LastIndexOf(' ');
            if (space > 0 && int.TryParse(part[(space + 1)..].Replace("%", ""), System.Globalization.NumberStyles.AllowLeadingSign,
                    System.Globalization.CultureInfo.InvariantCulture, out int value))
                list.Add((part[..space], value));
            else
                list.Add((part, 0));
        }
        return list;
    }

    private static IEnumerable<string> Kinds(string bonuses) =>
        Bonuses(bonuses).Select(b => b.Kind).Distinct().Order(StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"), true));

    /// <summary>A bonused group's usual value of each bonus (the middle of its sellers' items).</summary>
    public static Dictionary<string, int> TypicalBonuses(IEnumerable<string> bonusTexts)
    {
        var values = new Dictionary<string, List<double>>();
        foreach (var text in bonusTexts)
            foreach (var (kind, value) in Bonuses(text))
                (values.TryGetValue(kind, out var l) ? l : values[kind] = []).Add(value);
        return values.ToDictionary(kv => kv.Key, kv => (int)Math.Round(Median([.. kv.Value.Order()])));
    }

    /// <summary>A bonused item at least as good as its group's usual: every bonus as high as the usual value (higher is
    /// better, also for the minus ones: -13 beats -14). Only then its low price is a deal, not a poorer roll.</summary>
    public static bool AsGoodAsUsual(string bonuses, IReadOnlyDictionary<string, int>? typical) =>
        typical is { Count: > 0 } && Bonuses(bonuses).All(b => !typical.TryGetValue(b.Kind, out int usual) || b.Value >= usual);
}
