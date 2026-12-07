using SekoBot.Config;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: what the seller really pays for each item, as its "sell?" question said (the price for one, by the
/// name with its "+N"), kept in veri\gorunum-satis-fiyatlari.json and shared by every PARDUS. The saved item data's
/// price is a guess for some (seen: upgraded items, materials, herbs, chests off): once sold, this one is used.
/// </summary>
internal static class VisionPriceBook
{
    /// <summary>
    /// The seller's cut: the price written under an item (and in its "sell?" question) is not all paid; the game
    /// takes this share (seen: "Satış için %25 vergi alınacak", 160 → 120, 1.600 → 1.200, 100 → 75).
    /// </summary>
    public const int TaxPercent = 25;

    /// <summary>What is really paid for a price written at the seller.</summary>
    public static long AfterTax(long price) => price * (100 - TaxPercent) / 100;

    public static string FilePath => Path.Combine(ProfileStore.Directory, "gorunum-satis-fiyatlari.json");

    private static readonly object Gate = new();
    private static Dictionary<string, long>? _known;
    private static DateTime _readAt = DateTime.MinValue;
    /// <summary>For tests: the book kept in memory only.</summary>
    internal static bool NoFile { get; set; }

    private static Dictionary<string, long> Known()
    {
        lock (Gate)
        {
            if (_known == null || !NoFile && DateTime.Now - _readAt > TimeSpan.FromMinutes(1))
            {
                _readAt = DateTime.Now;
                bool first = !NoFile && !File.Exists(FilePath);
                _known = NoFile ? _known ?? [] : SharedFile.Update<Dictionary<string, long>>(FilePath, all =>
                {
                    if (first)
                        foreach (var (key, one) in FromLog(Path.Combine(ProfileStore.Directory, "gunluk.txt")))
                            all.TryAdd(key, one);
                }) ?? _known ?? [];
            }
            return _known;
        }
    }

    private static readonly System.Text.RegularExpressions.Regex Sold = new(@"💰 Satıldı: (?<name>.+?) \((?<price>[\d.]+) yang[;)]",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// The prices of the sales already written in the log (the book started): only items that don't stack (the log
    /// says the price paid for the whole stack, not how many).
    /// </summary>
    internal static IEnumerable<(string Key, long One)> FromLog(string log)
    {
        if (!File.Exists(log))
            yield break;
        IEnumerable<string> lines;
        try { lines = File.ReadAllLines(log); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var line in lines)
        {
            if (Sold.Match(line) is not { Success: true } m || VisionItems.Find(m.Groups["name"].Value) is not { } info
                || VisionBagMap.Stacks(info) || !long.TryParse(m.Groups["price"].Value.Replace(".", ""), out long price) || price <= 0)
                continue;
            yield return (VisionItems.Plain(info.Name), price);
        }
    }

    /// <summary>The seller's question read: the price of one kept.</summary>
    public static void Learn(string name, int count, long price)
    {
        string key = VisionItems.Plain(name);
        if (key.Length < 2 || price <= 0 || count <= 0)
            return;
        long one = price / count;
        lock (Gate)
        {
            var known = Known();
            if (known.TryGetValue(key, out long had) && had == one)
                return;
            known[key] = one;
        }
        if (!NoFile)
            Background.Forget(Task.Run(() => SharedFile.Update<Dictionary<string, long>>(FilePath, all => all[key] = one)), "Satış fiyatı kaydı");
    }

    /// <summary>Every item sold at the seller so far (its plain name).</summary>
    public static IReadOnlyCollection<string> KnownNames()
    {
        lock (Gate)
            return [.. Known().Keys];
    }

    /// <summary>What the seller pays for one (null: never sold yet).</summary>
    public static long? Price(string name) =>
        Known().TryGetValue(VisionItems.Plain(name), out long p) ? p : null;

    /// <summary>
    /// The seller's price for one, and whether it is sure (seen at the seller) or the saved item data's guess. Null:
    /// neither known.
    /// </summary>
    public static (long Price, bool Sure)? ShopPrice(string name)
    {
        if (Price(name) is long sure)
            return (sure, true);
        lock (Gate)
            if (Guesses.TryGetValue(name, out var guess))
                return guess;
        // Known by its picture only: its name without "+N" (the plain one's price).
        var info = VisionItems.Find(name) ?? (name.Contains('+') ? null : VisionItems.Find(name + "+0"));
        (long, bool)? found = info is { Sell: > 0 } ? (info.Sell, false) : null;
        lock (Gate)
            Guesses[name] = found;
        return found;
    }

    /// <summary>The saved item data's prices looked up (the side panel asks often; the search is slow).</summary>
    private static readonly Dictionary<string, (long Price, bool Sure)?> Guesses = [];
}
