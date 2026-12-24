using System.Text.RegularExpressions;
using SekoBot.UI;

namespace SekoBot.Bot;

/// <summary>
/// The quick search of the market's items (the user, 2026-12-24: "yan panelden eşya arama"): words in any order, without the
/// Turkish signs, a slip of a letter forgiven when nothing matches as typed; "&lt;5m" / "5m altı" and "&gt;500k" / "500k üstü" limit the price.
/// </summary>
internal sealed partial class ItemSearch
{
    private readonly record struct Line(MarketListing Sale, string Name, string All);
    private readonly List<Line> _lines;

    public int Count => _lines.Count;

    public ItemSearch(IEnumerable<MarketListing> sales)
    {
        var plain = new Dictionary<string, string>(StringComparer.Ordinal);
        string Plain(string text) => plain.TryGetValue(text, out string? known) ? known : plain[text] = PlainName(text);
        _lines = [.. sales.OrderBy(s => s.UnitPrice).Select(s =>
        {
            string name = Plain(s.Name);
            return new Line(s, name, s.Bonuses.Length == 0 ? name : name + " " + Plain(s.Bonuses));
        })];
    }

    /// <summary>As <see cref="QuickFind.Plain"/>, the "+9" of a name kept as a word of its own.</summary>
    private static string PlainName(string text)
    {
        string plain = QuickFind.Plain(text.Replace("+", " artı"));
        return PlusWord().Replace(plain, "+$1");
    }

    [GeneratedRegex(@"\barti(\d+)")] private static partial Regex PlusWord();
    [GeneratedRegex(@"[<>]\s*(?<p>\d[\d.,]*\s*(?:k|bin|mn|m|milyon|mr|b|milyar)?)(?=\s|$)|(?<=^|\s)(?<p>\d[\d.,]*\s*(?:k|bin|mn|m|milyon|mr|b|milyar)?)\s*(?<w>altı|alti|üstü|ustu)(?=\s|$)", RegexOptions.IgnoreCase)]
    private static partial Regex Limit();

    /// <summary>What was typed: the words, and the price a piece may have.</summary>
    internal static (string[] Words, long Least, long Most) Read(string typed)
    {
        long least = 0, most = 0;
        string rest = Limit().Replace(typed, m =>
        {
            if (YangText.Parse(m.Groups["p"].Value) is not long price)
                return m.Value;
            if (m.Value[0] == '<' || m.Groups["w"].Value.StartsWith("alt", StringComparison.OrdinalIgnoreCase)) most = price;
            else least = price;
            return " ";
        });
        return (PlainName(rest).Split(' ', StringSplitOptions.RemoveEmptyEntries), least, most);
    }

    /// <summary>What was found, the cheapest first (those with every word in the name before those with one in the bonuses).</summary>
    public (List<MarketListing> Shown, int All) Find(string typed, int most = 200)
    {
        var (words, least, limit) = Read(typed);
        if (words.Length == 0)
            return ([], 0);
        bool Priced(MarketListing s) => (least <= 0 || s.UnitPrice >= least) && (limit <= 0 || s.UnitPrice <= limit);
        static bool Has(string text, string word)
        {
            // From a word's beginning ("taş" isn't "kumtaşı"); numbers and "+9" as whole words.
            bool whole = word[0] == '+' || char.IsDigit(word[0]);
            for (int at = text.IndexOf(word, StringComparison.Ordinal); at >= 0; at = text.IndexOf(word, at + 1, StringComparison.Ordinal))
                if ((at == 0 || text[at - 1] == ' ') && (!whole || at + word.Length == text.Length || text[at + word.Length] == ' '))
                    return true;
            return false;
        }
        var found = _lines.Where(l => words.All(w => Has(w[0] == '+' ? l.Name : l.All, w)) && Priced(l.Sale)).ToList();
        if (found.Count == 0 && words.Any(w => w.Length >= 4))
        {
            var near = new Dictionary<string, bool>(StringComparer.Ordinal);
            bool Near(string name) => near.TryGetValue(name, out bool known) ? known
                : near[name] = words.All(w => Has(name, w) || w.Length >= 4 && name.Split(' ').Any(n => QuickFind.Near(n, w)));
            found = [.. _lines.Where(l => Near(l.Name) && Priced(l.Sale))];
        }
        return ([.. found.OrderBy(l => words.All(w => Has(l.Name, w)) ? 0 : 1).Take(most).Select(l => l.Sale)], found.Count);
    }
}
