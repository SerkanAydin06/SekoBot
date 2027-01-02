using SekoBot.Config;
using SekoBot.Update;

namespace SekoBot.UI;

/// <summary>
/// Every bot from one Telegram chat (the user, 2026-12-25: "telegram komutları … çok daha pro"): the list of the bots with
/// buttons under it, and commands that name a bot ("/dur ali", "/ekran hepsi"). Only the words and the reading of them;
/// who does it: <see cref="MainForm"/>, over <see cref="LiveLine"/>.
/// </summary>
internal static class TelegramHub
{
    internal sealed record Bot(string Name, BotCard Card, TimeSpan Age);

    /// <summary>Not heard of this long: not in the list any more; a little shorter: told so.</summary>
    internal static readonly TimeSpan Gone = TimeSpan.FromMinutes(20), Late = TimeSpan.FromMinutes(3);

    /// <summary>The commands a bot takes from another computer. Nothing else is ever passed on.</summary>
    internal static readonly string[] Passed = ["durum", "ekran", "dur", "basla", "restart", "kapat", "guncelle", "yaz", "sat", "kanal", MachineCare.ShutDown];

    /// <summary>A command said to a bot (or all): "/dur ali" → dur, [Ali]; null: no bot is named (or none is called so).</summary>
    internal static (string What, string[] Names)? Parse(string text, IReadOnlyList<string> bots)
    {
        var words = text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string what = TelegramNotifier.Command(text) switch { "d" or "status" => "durum", "stop" => "dur", "start" => "basla", "yenidenbaslat" => "restart", var w => w };
        if (words.Length < 2 || !Passed.Contains(what) || what == "yaz")
            return null;
        // "basla ali pazar": the work it begins.
        if (what == "basla" && words.Length > 2 && MainForm.WorkMeant(text) != null)
        {
            what += " " + words[^1];
            words = words[..^1];
        }
        string who = CharacterSettings.Fold(string.Join(' ', words[1..]));
        if (who is "hepsi" or "hepsini" or "tumu" or "tumunu" or "tüm" or "tümü" or "tümünü")
            return bots.Count > 0 ? (what, [.. bots]) : null;
        return Named(who, bots) is { } name ? (what, [name]) : null;
    }

    /// <summary>The bot meant: its name, or the beginning / a piece only one has.</summary>
    internal static string? Named(string who, IReadOnlyList<string> bots)
    {
        who = CharacterSettings.Fold(who);
        if (who.Length == 0)
            return null;
        if (bots.FirstOrDefault(b => CharacterSettings.Fold(b) == who) is { } same)
            return same;
        var begin = bots.Where(b => CharacterSettings.Fold(b).StartsWith(who, StringComparison.Ordinal)).ToList();
        if (begin.Count == 1)
            return begin[0];
        var piece = who.Length < 3 ? [] : bots.Where(b => CharacterSettings.Fold(b).Contains(who, StringComparison.Ordinal)).ToList();
        return piece.Count == 1 ? piece[0] : null;
    }

    internal static string Light(Bot b) => b.Age > Late ? "⚪" : !b.Card.Running ? b.Card.Now.Contains("mola", StringComparison.CurrentCultureIgnoreCase) ? "☕" : "🔴"
        : b.Card.Tone is Tone.Red or Tone.Amber ? "🟠" : "🟢";

    /// <summary>One line on a bot, beside its name.</summary>
    internal static string Brief(Bot b) => string.Join(" · ", new[] { b.Card.Level > 0 ? $"Sv {b.Card.Level}" : "", b.Card.Mode, b.Card.Now }.Where(x => x.Length > 0));

    /// <summary>The list: a few lines a bot, the sum on top.</summary>
    internal static string List(IReadOnlyList<Bot> bots, DateTime now)
    {
        if (bots.Count == 0)
            return "🤖 Şu an haber gelen bot yok.\nBotların listesi için ana bilgisayarda \"Tüm günlükler\" açılmış olmalı.";
        var live = bots.Where(b => b.Age <= Late && b.Card.Running).ToList();
        var lines = new List<string> { $"🤖 Botlar · {live.Count}/{bots.Count} çalışıyor · {now:HH:mm}" };
        long exp = live.Where(b => b.Card.Mode == "Farm").Sum(b => AllLogsForm.PerHour(b.Card.Exp, b.Card.Run) ?? 0), yang = live.Sum(b => b.Card.Yang);
        if (exp > 0)
            lines.Add($"⭐ saatte {Short(exp)} EXP · 💰 bu oturumlarda {Short(yang)} yang");
        foreach (var b in bots)
        {
            var c = b.Card;
            lines.Add("");
            lines.Add($"{Light(b)} {b.Name}" + (c.Level > 0 ? $" · Sv {c.Level}" : "") + (c.Mode.Length > 0 ? " · " + c.Mode : ""));
            if (b.Age > Late)
            {
                lines.Add($"   {(int)b.Age.TotalMinutes} dakikadır haber yok");
                continue;
            }
            if (c.Now.Length > 0)
                lines.Add("   " + c.Now);
            if (c.Shops != null)
                lines.Add("   " + c.Shops.Line);
            if (c.Mode == "Farm")
                lines.Add($"   {(c.Hp is { } hp ? $"❤ %{hp * 100:0} · " : "")}⚔ {c.Kills:N0} mob · ⭐ {Short(c.Exp)}"
                    + (AllLogsForm.PerHour(c.Exp, c.Run) is long rate ? $" ({Short(rate)}/sa)" : "") + (c.Deaths > 0 ? $" · 💀 {c.Deaths}" : ""));
            if (c.Mode is "Farm" or "" && (c.BagFree != null || c.HpPotions != null))
                lines.Add("   " + string.Join(" · ", new[] { c.BagFree is { } free ? $"🎒 {free} boş" : "", c.HpPotions is { } red ? $"🧪 {red:N0}/{c.MpPotions ?? 0:N0}" : "", c.Run.Length > 0 ? "⏱ " + c.Run : "" }.Where(x => x.Length > 0)));
            if (c.Alert.Length > 0)
                lines.Add("   ⚠ " + c.Alert);
        }
        return string.Join("\n", lines);
    }

    /// <summary>Under the list: a button a bot, then what is for all of them.</summary>
    internal static TelegramButton[][] ListButtons(IReadOnlyList<Bot> bots)
    {
        var rows = bots.Select(b => new TelegramButton($"{Light(b)} {b.Name}", "durum " + b.Name)).Chunk(2).ToList();
        rows.Add([new("🔄 Yenile", "botlar"), new("🖼 Pano", "pano"), new("📸 Ekranlar", "ekran hepsi"), new("📊 Rapor", "rapor")]);
        if (bots.Any(b => b.Card.Running && b.Age <= Late))
            rows.Add([new("⏹ Hepsini durdur", "sor dur hepsi")]);
        else if (bots.Count > 0)
            rows.Add([new("▶ Hepsini başlat", "sor basla hepsi")]);
        return [.. rows];
    }

    /// <summary>Under one bot's state.</summary>
    internal static TelegramButton[][] BotButtons(string name, bool running) =>
    [
        [new("🔄 Yenile", "durum " + name), new("📸 Ekran", "ekran " + name), running ? new("⏹ Durdur", "dur " + name) : new("▶ Başlat", "basla " + name)],
        .. running ? new TelegramButton[][] { [new("💰 Satışa git", "sat " + name), new("🔀 Kanal değiştir", "sor kanal " + name)] } : [],
        [new("♻ Oyunu yeniden aç", "sor restart " + name), new("⬅ Botlar", "botlar")],
    ];

    /// <summary>"sor dur hepsi": asked once more before it is done.</summary>
    internal static (string Text, TelegramButton[][] Buttons)? Question(string text)
    {
        var words = text.Trim().TrimStart('/').Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 3 || words[0] != "sor")
            return null;
        string who = words[2] == "hepsi" ? "Bütün botlar" : words[2];
        string? ask = words[1] switch
        {
            "dur" => who + " durdurulsun mu?", "basla" => who + " başlatılsın mı?", "kapat" => who + ": oyun kapatılsın mı?", "kanal" => who + " başka kanala geçsin mi?",
            "makinekapat" => (words[2] == "hepsi" ? "Açık makinelerin hepsi" : words[2]) + " kapatılsın mı? Windows normal kapanır; kapanmazsa gücü kesilir.",
            "birak" => who + " aranan listesinden çıkarılsın mı?", "restart" => who + ": oyun kapatılıp yeniden açılsın mı? Bot kaldığı yerden sürer.", _ => null,
        };
        return ask == null ? null : ("❓ " + ask, [[new("✅ Evet", words[1] + " " + words[2]), new("✖ Vazgeç", words[1] == "birak" ? "arananlar" : words[1] == "makinekapat" ? "makineler" : words[2] == "hepsi" ? "botlar" : "durum " + words[2])]]);
    }

    /// <summary>A notice about a bot ("⚠ Ali 12 dakikadır duruyor"): its buttons.</summary>
    internal static TelegramButton[][]? NoticeButtons(string text, IEnumerable<string> bots) =>
        bots.OrderByDescending(b => b.Length).FirstOrDefault(b => text.Contains(" " + b + " ", StringComparison.Ordinal)) is not { } name ? null
            : [[new("📸 Ekran", "ekran " + name), new("ℹ Durum", "durum " + name), new("▶ Başlat", "basla " + name)]];

    /// <summary>Whether a button pressed in this chat reaches the bot: this PARDUS reads the chat, or is on the line of the one that does.</summary>
    internal static bool Read(BotProfile p) => p.TelegramCommands && Instance.IsFirst || LiveLine.Up;

    /// <summary>What can be done about a bot's own notice, one press away; null: nothing to do about it. The name goes along: the
    /// computer that reads the chat may be another one.</summary>
    internal static TelegramButton[][]? Under(string text, string name, bool read)
    {
        if (!read || name.Length == 0)
            return null;
        TelegramButton screen = new("📸 Ekran", "ekran " + name), state = new("ℹ Durum", "durum " + name);
        bool Is(params string[] signs) => signs.Any(s => text.StartsWith(s, StringComparison.Ordinal));
        return Is("🔴") ? [[new("♻ Oyunu aç", "restart " + name), state]]
            : Is("⏹", "🧱 Bot durdu") || Is("🎣") && text.Contains("balık tutma durdu", StringComparison.Ordinal) ? [[new("▶ Başlat", "basla " + name), screen, state]]
            : Is("⚠", "💀", "⚔", "🧱", "🧪") ? [[screen, state, new("⏹ Durdur", "dur " + name)]] : null;
    }

    /// <summary>The bot a command names that isn't known here: it isn't done to this computer's own instead. Null: nobody is named.</summary>
    internal static string? Unknown(string text)
    {
        var words = text.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.Length == 2 && TelegramNotifier.Command(text) is "durum" or "ekran" or "dur" or "basla" or "restart" or "kapat" or "sat" or "kanal"
            && MainForm.WorkMeant("x " + words[1]) == null ? words[1] : null;
    }

    private static readonly System.Globalization.CultureInfo Tr = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
    internal static string Short(long value) => value >= 1_000_000_000 ? (value / 1e9).ToString("0.##", Tr) + " milyar" : value >= 1_000_000 ? (value / 1e6).ToString("0.##", Tr) + " milyon"
        : value >= 10_000 ? (value / 1000).ToString("0", Tr) + " bin" : value.ToString("N0", Tr);
}
