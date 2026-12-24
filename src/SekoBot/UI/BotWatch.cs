using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>
/// Looks after the bots on the computer that keeps all their logs: one that stops telling, farms without killing anything or
/// stands stopped for long is told of on Telegram, and again when it goes on (the user, 2026-12-24). What the user did
/// himself (stopped it) is nothing to tell.
/// </summary>
internal sealed class BotWatch
{
    internal static readonly TimeSpan SilentAfter = TimeSpan.FromMinutes(10), IdleAfter = TimeSpan.FromMinutes(15), MarketIdleAfter = TimeSpan.FromMinutes(30),
        StoppedAfter = TimeSpan.FromMinutes(10), NewsWithin = TimeSpan.FromMinutes(5), Asleep = TimeSpan.FromMinutes(3);

    internal enum Trouble { None, Silent, Idle, Stopped }

    private sealed class Bot
    {
        public DateTime MovedAt, WorkedAt, TroubleAt;
        public (int, long, string) Did;
        public string Mode = "";
        public bool Working;
        public Trouble Told;
    }

    /// <param name="Seen">When it last told something.</param>
    /// <param name="Stopped">Why it last stopped, by its log.</param>
    internal sealed record Look(string Name, BotCard Card, DateTime Seen, Func<string> Stopped);

    private readonly Dictionary<string, Bot> _bots = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _lookedAt, _from;

    /// <summary>What to tell now.</summary>
    public List<string> Tick(IEnumerable<Look> bots, DateTime now)
    {
        // This computer slept (or PARDUS just began): nobody could tell anything meanwhile.
        if (now - _lookedAt > Asleep)
        {
            _from = now;
            foreach (var b in _bots.Values)
                b.MovedAt = b.WorkedAt = now;
        }
        _lookedAt = now;
        var silent = new List<string>();
        var tell = new List<string>();
        foreach (var look in bots)
        {
            var c = look.Card;
            if (!_bots.TryGetValue(look.Name, out var b))
            {
                // One that was off all along isn't missed.
                if (now - look.Seen > NewsWithin)
                    continue;
                _bots[look.Name] = b = new Bot { MovedAt = now, WorkedAt = now };
            }
            var trouble = Trouble.None;
            if (now - (look.Seen > _from ? look.Seen : _from) >= SilentAfter)
                trouble = b.Working || b.Told == Trouble.Silent ? Trouble.Silent : Trouble.None;
            else if (now - look.Seen <= NewsWithin)
            {
                var did = c.Mode == "Farm" ? (c.Kills, c.Exp, "") : (0, 0L, c.Now);
                if (!c.Running || did != b.Did || c.Mode != b.Mode)
                    (b.MovedAt, b.Did, b.Mode) = (now, did, c.Mode);
                if (c.Running)
                    (b.Working, b.WorkedAt) = (true, now);
                bool rests = c.Now.Contains("mola", StringComparison.CurrentCultureIgnoreCase);
                if (c.Running && !rests && c.Mode is "Farm" or "Pazar" && now - b.MovedAt >= (c.Mode == "Farm" ? IdleAfter : MarketIdleAfter))
                    trouble = Trouble.Idle;
                else if (!c.Running && rests)
                    b.WorkedAt = now;
                else if (!c.Running && b.Working && now - b.WorkedAt >= StoppedAfter)
                {
                    if (ByUser(c.Now) || ByUser(look.Stopped()))
                        b.Working = false; // not missed any more
                    else
                        trouble = Trouble.Stopped;
                }
            }
            else
                continue; // a little late: neither well nor in trouble
            if (trouble == b.Told)
                continue;
            if (trouble == Trouble.None)
            {
                if (c.Running)
                    tell.Add($"✅ {look.Name} yeniden çalışıyor ({Minutes(now - b.TroubleAt)} sürdü).");
                b.Told = Trouble.None;
                continue;
            }
            if (b.Told == Trouble.None)
                b.TroubleAt = now - (trouble == Trouble.Silent ? now - look.Seen : trouble == Trouble.Idle ? now - b.MovedAt : now - b.WorkedAt);
            b.Told = trouble;
            switch (trouble)
            {
                case Trouble.Silent:
                    silent.Add($"{look.Name} (son haber {look.Seen.ToLocalTime():HH:mm}: {Said(c)})");
                    b.Working = false; // told once; missed again only after it worked again
                    break;
                case Trouble.Idle when c.Mode == "Farm":
                    tell.Add($"⚠ {look.Name} {Minutes(now - b.MovedAt)}dır hiç mob kesmedi.\nŞu an: {Said(c)}" + (c.Alert.Length > 0 ? "\nUyarı: " + c.Alert : ""));
                    break;
                case Trouble.Idle:
                    tell.Add($"⚠ {look.Name} pazarda {Minutes(now - b.MovedAt)}dır ilerlemiyor.\nŞu an: {Said(c)}");
                    break;
                default:
                    string why = look.Stopped();
                    tell.Add($"⚠ {look.Name} {Minutes(now - b.WorkedAt)}dır duruyor.\nSebep: {(why.Length > 0 ? why : Said(c))}");
                    break;
            }
        }
        if (silent.Count > 0)
            tell.Insert(0, (silent.Count == 1 ? "⚠ Bottan haber gelmiyor: " + silent[0] : "⚠ Bu botlardan haber gelmiyor:\n• " + string.Join("\n• ", silent))
                + "\nPARDUS ya da makine kapanmış, donmuş veya interneti kesilmiş olabilir. Sen kapattıysan sorun yok.");
        return tell;
    }

    private static string Said(BotCard c) => c.Now.Length > 0 ? c.Now : "bilinmiyor";
    private static string Minutes(TimeSpan t) => t.TotalMinutes < 60 ? $"{Math.Max(1, (int)t.TotalMinutes)} dakika" : $"{(int)t.TotalHours} saat {t.Minutes} dakika";

    /// <summary>Stopped by the user or because the work was done (each bot tells that itself).</summary>
    internal static bool ByUser(string why) => new[] { "kullanıcı", "F11", "Telegram'dan", "hedef", "tüm botlar" }.Any(w => why.Contains(w, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>The bots of <paramref name="folder"/> as they are now.</summary>
    public static List<Look> Read(string folder)
    {
        var all = new List<Look>();
        foreach (string key in BotLogReader.Keys(folder, TimeSpan.FromHours(3)))
        {
            var reader = new BotLogReader(folder, key);
            var lines = new Lazy<List<string>>(() => reader.Read());
            if (BotLogReader.CardOf(folder, key) is var (card, seen))
                all.Add(new Look(key, card, seen, () => WhyStopped(lines.Value)));
        }
        return all;
    }

    /// <summary>The reason in the last "Bot durdu: …" line.</summary>
    internal static string WhyStopped(IEnumerable<string> lines)
    {
        const string mark = "Bot durdu: ";
        return lines.LastOrDefault(l => l.Contains(mark, StringComparison.Ordinal)) is { } line ? line[(line.IndexOf(mark, StringComparison.Ordinal) + mark.Length)..].Trim() : "";
    }
}
