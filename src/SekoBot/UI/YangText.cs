using System.Globalization;
using System.Text.RegularExpressions;

namespace SekoBot.UI;

/// <summary>Prices typed the way people write them: "4,5m", "500 bin", "1.250.000", "2 milyar".</summary>
internal static partial class YangText
{
    [GeneratedRegex(@"^(?<n>\d+(?:[.,]\d+)*)\s*(?<u>k|b|bin|m|mn|milyon|mr|milyar)?(?:\s*yang)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Form();

    /// <summary>The price typed; empty: 0; null: not a price. "b" is milyar, as the lists write it ("1,2b").</summary>
    public static long? Parse(string text)
    {
        text = text.Trim();
        if (text.Length == 0)
            return 0;
        if (Form().Match(text) is not { Success: true } m)
            return null;
        string n = m.Groups["n"].Value;
        decimal by = m.Groups["u"].Value.ToLowerInvariant() switch
        {
            "k" or "bin" => 1_000m, "m" or "mn" or "milyon" => 1_000_000m, "b" or "mr" or "milyar" => 1_000_000_000m, _ => 1m,
        };
        string[] parts = n.Split('.', ',');
        // Groups of three after the first: thousands ("1.250.000"); else one separator before a unit: a fraction ("4,5m").
        bool grouped = parts.Length > 1 && parts[0].Length <= 3 && parts.Skip(1).All(p => p.Length == 3);
        string plain;
        if (parts.Length == 1 || grouped && (by == 1 || parts.Length > 2))
            plain = string.Concat(parts);
        // "1.250 bin": a thousand and a quarter, or 1.250 thousand? Not guessed.
        else if (parts.Length == 2 && by > 1 && !(grouped && n.Contains('.')))
            plain = parts[0] + "." + parts[1];
        else
            return null;
        if (!decimal.TryParse(plain, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value) || value > 1_000_000_000_000m)
            return null;
        value *= by;
        return value > 1_000_000_000_000m ? null : (long)value;
    }

    /// <summary>"1.250.000" (0: empty, "no limit").</summary>
    public static string Show(long yang) => yang <= 0 ? "" : yang.ToString("N0", CultureInfo.GetCultureInfo("tr-TR"));
}
