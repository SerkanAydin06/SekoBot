using SekoBot.Update;
using SekoBot.Native;

namespace SekoBot.UI;

/// <summary>The virtual machines turned on and off, from the center and from Telegram. Off is Windows' own shutting down, asked of
/// the PARDUS inside (the machines have no VMware Tools: VMware can only cut their power, which is done only when told so).</summary>
internal sealed class MachineCare(Func<string, string, Task<(string Text, byte[]? Picture)>> order, Func<List<TelegramHub.Bot>> bots, Action<string> log)
{
    internal sealed record Row(Machines.Machine Machine, TelegramHub.Bot? Bot, string Doing);

    internal static readonly TimeSpan OffMost = TimeSpan.FromSeconds(150);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _doing = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The order the machine's own PARDUS shuts Windows down on.</summary>
    internal const string ShutDown = "pckapat";

    internal static TelegramHub.Bot? BotIn(Machines.Machine m, IEnumerable<TelegramHub.Bot> bots) => !m.On ? null
        : bots.Where(b => b.Age <= TelegramHub.Late && (b.Card.Cards is { Length: > 0 } cards ? m.Card.Length > 0 && cards.Contains(m.Card, StringComparer.OrdinalIgnoreCase)
            : m.Host.Length > 0 && b.Card.Machine.Equals(m.Host, StringComparison.OrdinalIgnoreCase))).MinBy(b => b.Age);

    public Task<List<Row>> LookAsync() => Task.Run(() =>
    {
        var now = bots();
        return Machines.All().Select(m => new Row(m, BotIn(m, now), _doing.GetValueOrDefault(m.File, ""))).ToList();
    });

    public async Task<string> OpenAsync(Machines.Machine m)
    {
        if (!_doing.TryAdd(m.File, "Açılıyor…"))
            return $"{m.Name}: bir işlem sürüyor.";
        try
        {
            log($"🖥 {m.Name} makinesi açılıyor.");
            string? wrong = await Task.Run(() => Machines.Start(m.File));
            return wrong == null ? $"▶ {m.Name} açıldı; Windows ve PARDUS'un gelmesi 1-2 dakika sürer." : $"⚠ {m.Name} açılamadı: {wrong}";
        }
        finally { _doing.TryRemove(m.File, out _); }
    }

    /// <param name="cut">The power cut if Windows doesn't shut down by itself (or no PARDUS answers there).</param>
    /// <returns>Whether it is off, and what to tell.</returns>
    public async Task<(bool Off, string Text)> CloseAsync(Row row, bool cut)
    {
        var m = row.Machine;
        if (!_doing.TryAdd(m.File, "Kapanıyor…"))
            return (false, $"{m.Name}: bir işlem sürüyor.");
        try
        {
            string why = "içindeki PARDUS cevap vermiyor";
            if (row.Bot is { } bot)
            {
                string answer = (await order(bot.Name, ShutDown)).Text;
                if (!answer.StartsWith('⚠'))
                {
                    for (var since = DateTime.UtcNow; DateTime.UtcNow - since < OffMost;)
                    {
                        await Task.Delay(3000);
                        if (!(await Task.Run(Machines.Running)).Contains(m.File.ToLowerInvariant()))
                            return Told(true, $"⏹ {m.Name} kapandı.");
                    }
                    why = "Windows 2 dakikada kapanmadı";
                }
            }
            if (!cut)
                return (false, $"{m.Name} kapanmadı: {why}.");
            string? wrong = await Task.Run(() => Machines.CutPower(m.File));
            return wrong == null ? Told(true, $"⏹ {m.Name} kapatıldı (gücü kesildi: {why}).") : Told(false, $"⚠ {m.Name} kapatılamadı: {wrong}");
        }
        finally { _doing.TryRemove(m.File, out _); }

        (bool, string) Told(bool off, string text)
        {
            log(text);
            return (off, text);
        }
    }

    /// <summary>One line on a machine.</summary>
    internal static string State(Row r) => r.Doing.Length > 0 ? r.Doing : !r.Machine.On ? "Kapalı" : r.Bot is { } b ? $"Açık · {b.Name}" + (b.Card.Mode.Length > 0 && b.Card.Running ? $" · {b.Card.Mode}" : b.Card.Running ? "" : " · duruyor") : "Açık · haber veren bot yok";

    // ── Telegram ──

    internal static (string Text, TelegramButton[][] Buttons) List(IReadOnlyList<Row> rows)
    {
        if (rows.Count == 0)
            return ("🖥 Bu bilgisayarda sanal makine bulunamadı.", []);
        var buttons = rows.Where(r => r.Doing.Length == 0).Select(r => r.Machine.On ? new TelegramButton("⏹ " + r.Machine.Name, "sor makinekapat " + r.Machine.Name) : new TelegramButton("▶ " + r.Machine.Name, "makineac " + r.Machine.Name)).Chunk(3).ToList();
        buttons.Add(rows.Any(r => r.Machine.On) ? [new("🔄 Yenile", "makineler"), new("⏹ Hepsini kapat", "sor makinekapat hepsi")] : [new("🔄 Yenile", "makineler")]);
        return ($"🖥 Makineler · {rows.Count(r => r.Machine.On)} açık\n\n" + string.Join("\n", rows.Select(r => $"{(r.Doing.Length > 0 ? "🟠" : r.Machine.On ? "🟢" : "⚪")} {r.Machine.Name}: {State(r)}")), [.. buttons]);
    }

    /// <summary>The machines meant by "klon-1", "klon 1" or "hepsi".</summary>
    internal static List<Row> Meant(string who, IReadOnlyList<Row> rows)
    {
        static string Bare(string s) => new([.. Config.CharacterSettings.Fold(s).Where(char.IsLetterOrDigit)]);
        string name = Bare(who);
        return name.Length == 0 ? [] : name is "hepsi" or "hepsini" ? [.. rows] : [.. rows.Where(r => Bare(r.Machine.Name) == name).Take(1)];
    }
}
