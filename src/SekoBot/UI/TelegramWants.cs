using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Update;

namespace SekoBot.UI;

/// <summary>The market's wanted list from Telegram: "/izle dolunay +8 5m" (told when it stands for that or less), "/arananlar",
/// "/birak dolunay". Nothing is bought by itself because of a message: that is only set in PARDUS.</summary>
internal static class TelegramWants
{
    internal const string Use = "🎯 Hangi eşyayı izleyeyim? Örnekler:\n/izle dolunay +8 5m\n/izle kutsama 800k\n/izle küpe max hp <3m\n/izle fasulyeli hamur (her fiyat)\n\nListe: /arananlar";
    /// <summary>What a button may carry (Telegram: 64 bytes).</summary>
    private const int MostBytes = 60;

    /// <summary>The words without the price, and the price (0: none said).</summary>
    internal static (string Item, long Most) Read(string words)
    {
        var (_, _, most) = ItemSearch.Read(words);
        var parts = words.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (most > 0)
        {
            int at = Array.FindIndex(parts, p => p.StartsWith('<'));
            // "<5m", "< 5m", "5m altı"
            var rest = at >= 0 ? parts.Where((_, i) => i != at && !(parts[at] == "<" && i == at + 1))
                : parts.Where((p, i) => !(YangText.Parse(p) is long v && v == most) && !(p.StartsWith("alt", StringComparison.OrdinalIgnoreCase) && i > 0));
            return (string.Join(' ', rest), most);
        }
        // "… 5m", "… 5 milyon", "… 800000"; "+8" and "taş 3" are the item's.
        for (int take = Math.Min(2, parts.Length - 1); take >= 1; take--)
            if (parts[^take][0] != '+' && char.IsDigit(parts[^take][0]) && YangText.Parse(string.Join(' ', parts[^take..])) is >= 1000 and long price)
                return (string.Join(' ', parts[..^take]), price);
        return (string.Join(' ', parts), 0);
    }

    /// <summary>What is asked for, by its right name when the market has it.</summary>
    /// <param name="found">The kind found in the market (<see cref="MarketAnswers.Pick"/>); null: not for sale now.</param>
    internal static MarketWant Want(string item, long most, string? found, int upgrades)
    {
        string name = found == null ? item : MarketPrice.NameOf(found);
        // "küpe max hp": the words that aren't in the item's name are a bonus; then any item with the other words will do.
        if (found != null && name != found)
        {
            string plain = QuickFind.Plain(name);
            var words = item.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToLookup(w => w[0] == '+' || plain.Contains(QuickFind.Plain(w), StringComparison.Ordinal));
            var kinds = MarketPrice.Bonuses(found[(name.Length + MarketPrice.BonusMark.Length)..]).Select(b => b.Kind)
                .Where(k => words[false].Any() && words[false].All(w => QuickFind.Plain(k).Contains(QuickFind.Plain(w), StringComparison.Ordinal))).Take(1).ToList();
            if (kinds.Count > 0 && words[true].Any())
                return new() { Name = string.Join(' ', words[true]), MaxPrice = most, Bonuses = [.. kinds.Select(k => new MarketBonus { Name = k })] };
        }
        // "kutsama": every plus of it, unless one was asked for.
        if (upgrades < 0 && name.LastIndexOf('+') is > 0 and int plus && int.TryParse(name[(plus + 1)..], out _))
            name = name[..plus].TrimEnd();
        return new() { Name = name, MaxPrice = most };
    }

    internal static (string Text, bool Changed) Add(List<MarketWant> list, MarketWant want)
    {
        string price = want.MaxPrice > 0 ? $"tanesi {BotEngine.MarketYang(want.MaxPrice)} yang ya da daha ucuza" : "fiyatı ne olursa olsun";
        if (list.Find(want.SameAs) is { } had)
        {
            if (had.BuyMost > 0)
                return ($"🎯 {had.Label()} zaten listede ve kendiliğinden alınıyor (≤ {BotEngine.MarketYang(had.MaxPrice)}, {had.Bought}/{had.BuyMost}). Fiyatı yalnız PARDUS'tan değiştirilir.", false);
            if (had.MaxPrice == want.MaxPrice)
                return ($"🎯 {want.Label()} zaten izleniyor ({price}).", false);
            had.MaxPrice = want.MaxPrice;
            return ($"🎯 {want.Label()}: sınır değişti, {price} çıkınca haber verilecek.", true);
        }
        list.Add(want);
        return ($"🎯 İzleniyor: {want.Label()} · {price} çıkınca haber verilecek.\nPazarı okuyan bir bot açık olmalı.", true);
    }

    /// <summary>The one meant: its name (the longest beginning), or the only one with these words.</summary>
    internal static MarketWant? Meant(IReadOnlyList<MarketWant> list, string words)
    {
        string plain = QuickFind.Plain(words);
        if (plain.Length == 0)
            return null;
        if (list.FirstOrDefault(w => QuickFind.Plain(w.Label()) == plain) is { } same)
            return same;
        var some = list.Where(w => QuickFind.Plain(w.Label()).Contains(plain, StringComparison.Ordinal)).ToList();
        return some.Count == 1 ? some[0] : null;
    }

    /// <param name="cheapest">The cheapest seen of it; null: none is for sale.</param>
    internal static string List(IReadOnlyList<MarketWant> list, Func<MarketWant, MarketListing?> cheapest)
    {
        if (list.Count == 0)
            return "🎯 Aranan listesi boş.\n\n" + Use;
        var lines = new List<string> { $"🎯 Arananlar · {list.Count}" };
        foreach (var w in list)
        {
            lines.Add("");
            lines.Add($"• {w.Label()} · {(w.MaxPrice > 0 ? "≤ " + BotEngine.MarketYang(w.MaxPrice) : "her fiyat")}{w.BuyLabel()}");
            lines.Add(cheapest(w) is not { } sale ? "   şu an satan görülmedi"
                : $"   en ucuzu {BotEngine.MarketYang(sale.UnitPrice)}{(w.MaxPrice <= 0 || sale.UnitPrice <= w.MaxPrice ? " ✅" : "")} · {sale.Owner}");
        }
        return string.Join("\n", lines);
    }

    internal static TelegramButton[][] Buttons(IReadOnlyList<MarketWant> list) =>
        [.. list.Take(12).Select(w => new TelegramButton("🗑 " + w.Label(), "sor birak " + Cut(w.Label()))).Chunk(2), [new("🔄 Yenile", "arananlar"), new("🛍 Alınanlar", "alislar"), new("🤖 Botlar", "botlar")]];

    private static string Cut(string text)
    {
        while (System.Text.Encoding.UTF8.GetByteCount("sor birak " + text) > MostBytes)
            text = text[..^1];
        return text.TrimEnd();
    }
}
