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
/// Items with bonuses are priced apart from the plain ones and by their bonuses and values (see <see cref="Key"/>).
/// </summary>
internal static class MarketPrice
{
    /// <summary>Over this many times the middle price: parked; under its this-th part: left out of the price.</summary>
    public const double ParkFactor = 3;

    /// <summary>Sellers needed before a price is "the usual one" (a deal is told against it).</summary>
    public const int SureSellers = 3;

    /// <param name="Agree">Sellers within the market price's band (fewer than half: the sellers don't agree on a price).</param>
    internal sealed record Result(double Market, double Low, double High, int Sellers, int Parked, int Agree = 0);

    /// <summary>The price from listings (piece price, seller); null without any.</summary>
    public static Result? Of(IEnumerable<(double Price, string Seller)> listings)
    {
        var all = listings.Where(l => l.Price > 0).ToList();
        if (all.Count == 0)
            return null;
        var perSeller = all.GroupBy(l => l.Seller, StringComparer.OrdinalIgnoreCase).Select(g => g.Min(l => l.Price)).Order().ToList();
        // The price most sellers are near (within ParkFactor×), the cheaper one when as many are near two: the middle of
        // all sellers alone took a parked price for the market's (2026-12-18: Mavi İksir(K) at 90 yang a piece from one
        // seller and 10 million from another was "10 million"; Kırmızı İksir(B) at 277 / 450 / 615.615 / 10 million
        // was "615.615", and the week's prices "rose 11.278 %").
        var near = perSeller.Select(p => perSeller.Where(q => q <= p * ParkFactor && q >= p / ParkFactor).ToList())
            .OrderByDescending(g => g.Count).ThenBy(g => g[0]).First();
        double middle = Median(near);
        var normal = perSeller.Where(p => p <= middle * ParkFactor && p >= middle / ParkFactor).ToList();
        if (normal.Count == 0)
            normal = near;
        int parked = all.Count(l => l.Price > middle * ParkFactor);
        return new Result(Median(normal), Quantile(normal, 0.25), Quantile(normal, 0.75), perSeller.Count, parked, normal.Count);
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
    /// one by its name and its bonuses with their values, alphabetical ("Tunç Ayakkabı+0 ✦ Max. HP +2000"). By the kinds
    /// alone the +1000 and the +2000 shared one price (200.000 and 3,3 million yang, seen).
    /// </summary>
    public static string Key(string name, string bonuses) => bonuses.Length == 0 ? name : name + BonusMark + string.Join(", ",
        bonuses.Split(", ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Order(Alphabet));

    private static readonly StringComparer Alphabet = StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"), true);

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

    /// <summary>
    /// What a bonused item is worth at least, when too few sell one with the very same bonuses: the market price of the
    /// nearest poorer ones (the same item with the same or fewer bonuses, none higher), taken nearest first until
    /// <see cref="SureSellers"/> sellers are in. A "+2000 HP" is worth no less than the "+1500" ones.
    /// Plain ones don't count (a plain Tahta Küpe stood at 50 million to hold its stall, any poor bonus looked a deal).
    /// </summary>
    public static Result? Floor(string bonuses, IEnumerable<(string Bonuses, IReadOnlyList<(double Price, string Seller)> Listings)> others)
    {
        var mine = Values(bonuses);
        var poorer = others.Where(o => o.Bonuses.Length > 0).Select(o => (Far: Behind(mine, Values(o.Bonuses)), o.Listings)).Where(o => o.Far > 0).OrderBy(o => o.Far).ToList();
        var taken = new List<(double Price, string Seller)>();
        var sellers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        double last = 0;
        foreach (var (far, listings) in poorer)
        {
            // Equally near ones go in together (their order means nothing).
            if (sellers.Count >= SureSellers && far > last + 1e-9)
                break;
            last = far!.Value;
            taken.AddRange(listings);
            sellers.UnionWith(listings.Where(l => l.Price > 0).Select(l => l.Seller));
        }
        return sellers.Count >= SureSellers ? Of(taken) : null;
    }

    // Kept: every bonused group is measured against all others of its item, the same few thousand texts read again and again
    // (2026-12-25: most of the 380 MB one look at the market's prices threw away). Only read, never changed.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Dictionary<string, int>> _values = new(StringComparer.Ordinal);

    private static Dictionary<string, int> Values(string bonuses)
    {
        if (_values.TryGetValue(bonuses, out var had))
            return had;
        if (_values.Count > 20_000)
            _values.Clear();
        return _values[bonuses] = Bonuses(bonuses).GroupBy(b => b.Kind).ToDictionary(g => g.Key, g => g.Sum(b => b.Value));
    }

    /// <summary>How far <paramref name="theirs"/> is behind <paramref name="mine"/> (a bonus missing: 1; a lower one: its
    /// share); null when it isn't the poorer one everywhere (a bonus more, a higher one, or mine has a minus they don't).</summary>
    private static double? Behind(Dictionary<string, int> mine, Dictionary<string, int> theirs)
    {
        if (theirs.Keys.Any(k => !mine.ContainsKey(k)))
            return null;
        double far = 0;
        foreach (var (kind, value) in mine)
        {
            if (!theirs.TryGetValue(kind, out int other))
            {
                if (value < 0)
                    return null;
                far += 1;
            }
            else if (other > value)
                return null;
            else
                far += (double)(value - other) / Math.Max(1, Math.Abs(value));
        }
        return far;
    }
}
