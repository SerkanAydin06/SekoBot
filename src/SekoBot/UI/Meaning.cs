using System.Text.RegularExpressions;
using SekoBot.Bot;
using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>
/// What a sentence written in the center means, as one of PARDUS's own commands (those Telegram has): "ali farma başla" → "basla Ali
/// farm", "hepsini durdur" → "sor dur hepsi", "09:00 makineleri kapat" → "plan 09:00 makine kapat hepsi". What is none of that is an
/// item looked for in the market.
/// </summary>
internal static partial class Meaning
{
    /// <summary>Stands in a command for the bot nobody named.</summary>
    public const string Who = "{0}";

    private static readonly HashSet<string> Known =
    [
        "ara", "fiyat", "izle", "birak", "plan", "plansil", "makineac", "makinekapat", "sor", "rapor", "ekran", "durum", "dur", "basla", "sat", "kanal", "kapat", "restart", "guncelle",
    ];

    [GeneratedRegex(@"\b([01]?\d|2[0-3])[:.][0-5]\d\b")]
    private static partial Regex Clock();

    private static string Plain(string s) => new([.. CharacterSettings.Fold(s).Select(c => c switch { 'ç' => 'c', 'ğ' => 'g', 'ö' => 'o', 'ş' => 's', 'ü' => 'u', _ => c })]);
    private static string Bare(string s) => new([.. Plain(s).Where(char.IsLetterOrDigit)]);

    /// <param name="exact">A button's command: done as it is.</param>
    public static string Of(string typed, IReadOnlyList<string> bots, IReadOnlyList<string> machines, bool exact = false)
    {
        string text = typed.Trim();
        if (exact || text.StartsWith('/'))
            return text.TrimStart('/');
        // Beside each word as written, the word without marks and what hangs on a name ("Ali'yi").
        var asked = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var words = asked.Select(w => Plain(w.Split('\'', '’')[0]).Trim(',', '!', '?', ';')).ToList();
        if (words.Count == 0)
            return "";
        bool Has(params string[] begins) => words.Any(w => begins.Any(b => w.StartsWith(b, StringComparison.Ordinal)));
        bool Is(params string[] whole) => words.Any(whole.Contains);

        string? machine = machines.OrderByDescending(m => m.Length).FirstOrDefault(m => Bare(m).Length > 2 && Bare(text).Contains(Bare(m), StringComparison.Ordinal));
        string? bot = words.Select(w => bots.OrderByDescending(b => b.Length).FirstOrDefault(b => Bare(b) is { Length: > 1 } n && w.StartsWith(n, StringComparison.Ordinal) && w.Length - n.Length <= 3)).FirstOrDefault(b => b != null)
            ?? words.Where(w => w.Length >= 4).Select(w => bots.Where(b => Bare(b).StartsWith(w, StringComparison.Ordinal)).ToList() is { Count: 1 } one ? one[0] : null).FirstOrDefault(b => b != null);
        bool all = Is("hepsi", "hepsini", "hepsinin", "butun", "tum", "tumu", "tumunu", "herkes") || bot == null && machine == null && Has("botlari", "makineleri", "vmleri");
        string? who = bot ?? (all ? "hepsi" : null);

        string? what = null;
        if (Has("makine") || Is("vm", "vmleri", "vmler") || machine != null && bot == null)
        {
            who = machine ?? (all ? "hepsi" : null);
            what = Has("kapat", "kapan") ? "makinekapat" : Is("ac", "acilsin", "acsin", "acar") ? "makineac" : null;
            if (what == null || who == null)
                return "makineler";
        }
        else if (Clock().IsMatch(text) || !Known.Contains(words[0]) || bot != null || all)
        {
            string? work = Has("farm") ? "farm" : Has("pazar") ? "pazar" : Has("balik", "balig") ? "balik" : null;
            what = Has("ekran") ? "ekran" : Has("kanal") ? "kanal" : Has("yeniden", "restart") ? "restart" : Has("guncelle") ? "guncelle"
                : Is("dur", "dursun") || Has("durdur") ? "dur" : Has("kapat") ? "kapat"
                : work != null && (Has("basla", "gecir", "gonder") || Is("gec", "gecsin", "git", "gitsin", "koy", "al") || bot != null && words.Count <= 2) ? "basla " + work
                : Has("basla") ? "basla" : (who != null || words.Count == 1) && (Is("sat", "satsin") || Has("satis")) ? "sat" : null;
        }
        else
            return text;

        if (Clock().Match(text) is { Success: true } clock && what != null)
        {
            string days = Has("her") && Has("gun") || Has("hergun") ? "her gün " : Is("hafta") && Has("sonu") ? "hafta sonu " : Is("hafta") && Has("ici") ? "hafta içi " : "";
            string? plan = what switch { "makinekapat" => "makine kapat", "makineac" => "makine ac", "basla" => null, "ekran" or "kanal" or "guncelle" => null, _ when what.StartsWith("basla ", StringComparison.Ordinal) => what[6..], _ => what };
            return plan == null ? "planlar" : $"plan {clock.Value} {days}{plan} {who ?? "hepsi"}";
        }
        if (what != null)
        {
            var parts = what.Split(' ');
            // Asked once more: what stops everything, or closes the game.
            string sure = parts[0] is "kapat" or "restart" or "kanal" or "makinekapat" || parts[0] == "dur" && who == "hepsi" ? "sor " : "";
            return $"{sure}{parts[0]} {who ?? (what == "ekran" ? "hepsi" : Who)}{(parts.Length > 1 ? " " + parts[1] : "")}";
        }
        if (bot != null && words.Count <= 4 && (words.Count == 1 || Has("ne", "durum", "yapiyor", "nasil", "nerede")))
            return "durum " + bot;
        if (Has("servet", "zengin") || Is("param", "yangim"))
            return "servet";
        if (Has("fiyat", "kaca") || Is("kac") && Is("para", "yang") || Is("ne") && Is("kadar"))
            return "fiyat " + Left("fiyat", "kaca", "kac", "para", "yang", "ne", "kadar", "eder", "satilir", "satiliyor");
        if (words.Count <= 5)
        {
            string? about = Is("ping", "pingler") || Has("baglanti") ? "ping" : Has("olum", "olen", "oldur") ? "olum" : Has("hedef") ? "hedef"
                : Has("firsat", "alsat", "al-sat") ? "firsat" : Has("oneri", "tavsiye") ? "oneri" : Has("alislar", "alinan", "aldikl") ? "alislar" : Has("oyuncu") ? "oyuncular" : Has("aranan") ? "arananlar" : Is("plan", "planlar", "planlari") ? "planlar"
                : Has("rapor", "kazanc", "kazandi") ? "rapor " + (Has("dun") ? "dün" : Has("hafta") ? "hafta" : Is("ay", "aylik") ? "ay" : Has("toplam") ? "toplam" : "bugün")
                : Is("durum", "botlar", "bot", "ozet") || Has("yapiyor") ? "botlar" : null;
            if (about != null)
                return about;
        }
        return "ara " + Left("ara", "bul", "goster", "var", "mi", "nerede", "satan", "kim");

        string Left(params string[] gone) => string.Join(' ', asked.Where((_, i) => !gone.Any(w => w == words[i] || w.Length > 4 && words[i].StartsWith(w, StringComparison.Ordinal))));
    }
}
