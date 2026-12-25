using System.Globalization;
using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>What the windows of PARDUS know, in words for Telegram: "/firsat", "/olum", "/hedef", "/servet".</summary>
internal static class TelegramAnswers
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");
    internal static readonly string[] Commands = ["firsat", "olum", "hedef", "servet", "oneri", "alislar"];

    private static string Yang(double value) => BotEngine.MarketYang(value);

    /// <summary>What is worth buying now ("Al-sat"), the most profit first.</summary>
    public static string Flips(IReadOnlyList<Flips.Row> rows, DateTime now)
    {
        if (rows.Count == 0)
            return "💹 Şu an gerçekten satıldığı fiyatın belirgin altında duran bir eşya yok.";
        var lines = new List<string> { $"💹 Al-sat: {rows.Count} eşya · toplam {Yang(rows.Sum(r => r.Cost))} ile tahmini {Yang(rows.Sum(r => r.Profit))} kâr" };
        foreach (var r in rows.OrderByDescending(r => r.Profit).Take(10))
        {
            var first = r.Buy[0];
            lines.Add("");
            lines.Add($"• {r.Name} — {r.Pieces:N0} adet, {Yang(r.Cost)} → kâr {Yang(r.Profit)}");
            lines.Add($"   satıldığı fiyat {Yang(r.Price)} · en ucuzu {first.Owner}: {(first.Count > 1 ? first.Count + " × " : "")}{Yang(first.UnitPrice)} ({MarketAnswers.Before(now - first.Seen)})");
        }
        lines.Add("");
        lines.Add("Tahmindir: satılmış fiyatlardan hesaplanır, dükkân bu arada satmış olabilir.");
        return string.Join("\n", lines);
    }

    /// <summary>The deaths of the last day, the newest first, with why.</summary>
    public static string Deaths(IEnumerable<(string Name, DeathNote Of)> all, DateTime now)
    {
        var last = all.Where(d => now - d.Of.At < TimeSpan.FromDays(1)).OrderByDescending(d => d.Of.At).ToList();
        if (last.Count == 0)
            return "💀 Son 24 saatte hiç ölüm yok.";
        var lines = new List<string> { $"💀 Son 24 saatte {last.Count} ölüm: " + string.Join(", ", last.GroupBy(d => d.Name).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}")) };
        foreach (var (name, of) in last.Take(12))
            lines.Add($"• {of.At:HH:mm} {name}: {DeathStory.Of(of).Title}");
        if (last.Count > 12)
            lines.Add($"… ve {last.Count - 12} ölüm daha.");
        return string.Join("\n", lines);
    }

    public static string Tips(IReadOnlyList<Advice.Tip> tips) => tips.Count == 0 ? "💡 Şu an kayıtlardan çıkan bir öneri yok; her şey yolunda görünüyor."
        : "💡 Kayıtlardan çıkan öneriler\n\n" + string.Join("\n\n", tips.Select(t => $"{t.Icon} {t.Title}\n   {t.Why}")) + "\n\nYalnız bilgi verir; ayarlara dokunulmaz.";

    public static string GoalsOf(IReadOnlyList<Goals.State> goals, DateTime now)
    {
        if (goals.Count == 0)
            return "🏁 Hedef yok. Bilgisayarda Analiz → Hedefler'den ekleyebilirsin.";
        var lines = new List<string> { "🏁 Hedefler" };
        foreach (var g in goals)
        {
            lines.Add("");
            lines.Add($"{g.Goal.Name}: {Goals.Words(g.Goal)}");
            lines.Add("   " + (g.Reached ? "✅ varıldı" : (g.Done is { } done ? TelegramText.Bar(done) + " · " : "")
                + (g.Hours is { } h ? $"~{Long(h)} farm kaldı" + (h < 24 * 60 ? $" (hiç durmazsa {now.AddHours(h).ToString("d MMMM HH:mm", Tr)})" : "") : "süre için daha çok farm gerekiyor") + (g.Guessed ? " ≈" : "")));
        }
        return string.Join("\n", lines);
    }

    private static string Long(double hours) => hours < 1 ? $"{Math.Max(1, (int)(hours * 60))} dakika" : hours < 48 ? $"{hours:0.#} saat" : $"{hours / 24:0.#} gün";

    /// <summary>What the bots bought by themselves: in all, each item's average, the last ones.</summary>
    public static string BoughtOf(IReadOnlyList<Purchase> all, DateTime now)
    {
        if (all.Count == 0)
            return "🛍 Botlar henüz kendiliğinden bir şey satın almadı.\n\nPazar → Arananlar'da bir ürüne \"otomatik al\" yazınca alınanlar burada görünür.";
        var lines = new List<string> { $"🛍 Kendiliğinden alınanlar · son {BuyBook.KeepDays} gün", $"Bugün {Yang(all.Where(p => p.At.Date == now.Date).Sum(p => p.Price))}, toplam {Yang(all.Sum(p => p.Price))} yang" };
        foreach (var kind in all.GroupBy(p => p.Item).OrderByDescending(g => g.Sum(p => p.Price)).Take(8))
        {
            int count = kind.Sum(p => p.Count);
            long paid = kind.Sum(p => p.Price);
            lines.Add("");
            lines.Add($"• {kind.Key}: {count:N0} adet, {Yang(paid)} (ortalama tanesi {Yang(paid / Math.Max(1, count))})");
            foreach (var p in kind.OrderByDescending(p => p.At).Take(5))
                lines.Add($"   {(p.At.Date == now.Date ? p.At.ToString("HH:mm") : p.At.ToString("dd.MM HH:mm"))} · {p.Count} adet · {Yang(p.Price)} · {p.Seller} ({p.Bot})");
        }
        return string.Join("\n", lines);
    }

    public static string WealthOf(IReadOnlyList<Wealth.Holder> all, DateTime now)
    {
        if (all.Count == 0)
            return "💰 Henüz çanta bilgisi gelen bot yok.";
        var lines = new List<string> { $"💰 Toplam servet ≈ {Yang(all.Sum(h => h.All))} (yang {Yang(all.Sum(h => h.Money))}, çantalar {Yang(all.Sum(h => h.Bag))}, üstlerindekiler {Yang(all.Sum(h => h.Worn))})" };
        foreach (var h in all.OrderByDescending(h => h.All))
        {
            lines.Add("");
            lines.Add($"{h.Name}: ≈ {Yang(h.All)} · yang {Yang(h.Money)}" + (now - h.At > TimeSpan.FromHours(1) ? $" ({MarketAnswers.Before(now - h.At)})" : ""));
            var best = h.Lines.Where(l => !l.Worn && l.Worth >= 10_000).OrderByDescending(l => l.Worth).Take(3).ToList();
            if (best.Count > 0)
                lines.Add("   çantada: " + string.Join(", ", best.Select(l => $"{(l.Count > 1 ? l.Count + " × " : "")}{l.Name} ({Yang(l.Worth)})")));
        }
        return string.Join("\n", lines);
    }
}
