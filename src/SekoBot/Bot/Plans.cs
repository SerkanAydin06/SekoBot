using System.Text.Json;
using System.Text.Json.Serialization;
using SekoBot.Config;

namespace SekoBot.Bot;

internal enum PlanDays { Once, Daily, Weekdays, Weekend }

/// <summary>Something to be done at a time of day: a bot begun, stopped or sent to sell, a machine turned on or off (the user asked
/// for the machines to be closed at nine in the morning night after night).</summary>
internal sealed class Plan
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    /// <summary>Minutes after midnight.</summary>
    public int At { get; set; }
    public PlanDays Days { get; set; }
    /// <summary>The order ("basla pazar", "dur", "makinekapat"…: <see cref="Plans.Works"/>).</summary>
    public string What { get; set; } = "";
    /// <summary>A bot's or a machine's name, or "hepsi".</summary>
    public string Who { get; set; } = Plans.All;
    public bool On { get; set; } = true;
    /// <summary>Made or turned on then: a time gone by before isn't made up for.</summary>
    public DateTime Since { get; set; }
    /// <summary>The time it was last done for (or let go by), and what came of it.</summary>
    public DateTime Last { get; set; }
    public string Result { get; set; } = "";

    [JsonIgnore] public string Clock => $"{At / 60:00}:{At % 60:00}";
    [JsonIgnore] public bool Machine => What.StartsWith("makine", StringComparison.Ordinal);
}

internal static class Plans
{
    public const string All = "hepsi";
    /// <summary>PARDUS closed or the computer asleep at that time: still done this much later, not after.</summary>
    internal static readonly TimeSpan LateMost = TimeSpan.FromMinutes(10);
    internal const int Most = 40;

    internal static readonly (string What, string Name)[] Works =
    [
        ("basla farm", "Farma başlat"), ("basla pazar", "Pazar takibine başlat"), ("basla balik", "Balığa başlat"), ("dur", "Durdur"), ("sat", "Satışa gönder"),
        ("restart", "Oyunu yeniden aç"), ("kapat", "Oyunu kapat"), ("makineac", "Makineyi aç"), ("makinekapat", "Makineyi kapat"),
    ];
    internal static readonly string[] DayNames = ["Bir kez", "Her gün", "Hafta içi", "Hafta sonu"];

    internal static string WorkName(string what) => Works.FirstOrDefault(w => w.What == what).Name ?? what;
    internal static string WhoName(Plan p) => p.Who != All ? p.Who : p.Machine ? "Bütün makineler" : "Bütün botlar";
    internal static string Words(Plan p) => $"{DayNames[(int)p.Days]} {p.Clock} · {WorkName(p.What)} · {WhoName(p)}";

    private static bool Fits(PlanDays days, DateTime day) => days switch
    {
        PlanDays.Weekdays => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday),
        PlanDays.Weekend => day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday,
        _ => true,
    };

    /// <summary>The next time after <paramref name="now"/>; null: turned off.</summary>
    internal static DateTime? Next(Plan p, DateTime now)
    {
        for (int d = 0; p.On && d < 8; d++)
            if (now.Date.AddDays(d).AddMinutes(p.At) is var at && at > now && at > p.Last && Fits(p.Days, at))
                return at;
        return null;
    }

    /// <summary>The time that has come and wasn't seen to; null: none.</summary>
    internal static DateTime? Came(Plan p, DateTime now)
    {
        for (int d = 0; p.On && d < 8; d++)
            if (now.Date.AddDays(-d).AddMinutes(p.At) is var at && at <= now && Fits(p.Days, at))
                return at > p.Last && at > p.Since ? at : null;
        return null;
    }

    /// <summary>Takes out what is to be done now, and lets go what is too late. Every one is marked before it is done: a PARDUS
    /// that closes on the way doesn't do it twice.</summary>
    internal static (List<Plan> Do, List<Plan> Missed) Take(List<Plan> plans, DateTime now)
    {
        var (todo, missed) = (new List<Plan>(), new List<Plan>());
        foreach (var p in plans)
        {
            if (Came(p, now) is not { } at)
                continue;
            p.Last = at;
            if (p.Days == PlanDays.Once)
                p.On = false;
            bool late = now - at > LateMost;
            p.Result = late ? $"{at:d MMM HH:mm} atlandı: PARDUS o saatte kapalıydı" : "Yapılıyor…";
            (late ? missed : todo).Add(p);
        }
        return (todo, missed);
    }

    /// <summary>"09:00 her gün makine kapat hepsi", "23:30 pazar ali", "7.15 hafta içi farm": the plan, or what is wrong with it.</summary>
    internal static (Plan? Plan, string Wrong) Parse(string text, IReadOnlyList<string> bots, IReadOnlyList<string> machines, DateTime now)
    {
        const string how = "Şöyle yaz: /plan 09:00 her gün makine kapat hepsi · /plan 01:00 farm ali · /plan 23:30 hafta içi pazar";
        var words = Plain(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        int clock = words.FindIndex(w => ClockOf(w) != null);
        if (clock < 0)
            return (null, "Saat anlaşılmadı. " + how);
        var plan = new Plan { At = ClockOf(words[clock])!.Value, Since = now };
        words.RemoveAt(clock);
        bool Has(params string[] row)
        {
            for (int i = 0; i + row.Length <= words.Count; i++)
                if (words.Skip(i).Take(row.Length).SequenceEqual(row))
                {
                    words.RemoveRange(i, row.Length);
                    return true;
                }
            return false;
        }
        if (Has("her", "gun") || Has("hergun"))
            plan.Days = PlanDays.Daily;
        else if (Has("hafta", "ici") || Has("haftaici"))
            plan.Days = PlanDays.Weekdays;
        else if (Has("hafta", "sonu") || Has("haftasonu"))
            plan.Days = PlanDays.Weekend;
        else if (!Has("bir", "kez"))
            Has("bugun");
        bool machine = Has("makine") || Has("makineyi") || Has("makineleri") || Has("makineler") || Has("vm");
        bool on = Has("ac"), off = Has("kapat");
        plan.What = machine ? on ? "makineac" : off ? "makinekapat" : ""
            : Has("farm") || Has("farma") ? "basla farm" : Has("pazar") || Has("pazara") ? "basla pazar" : Has("balik") || Has("baliga") ? "basla balik"
            : Has("dur") || Has("durdur") ? "dur" : Has("sat") || Has("satis") || Has("satisa") ? "sat" : Has("restart") ? "restart" : off ? "kapat" : "";
        if (plan.What.Length == 0)
            return (null, "Ne yapılacağı anlaşılmadı (farm, pazar, balık, dur, sat, kapat, makine aç, makine kapat). " + how);
        Has("basla");
        Has("baslat");
        string who = string.Join(' ', words);
        if (who is "" or All or "hepsini")
            return (plan, "");
        var names = machine ? machines : bots;
        string? named = names.FirstOrDefault(n => Bare(n) == Bare(who));
        if (named == null && names.Where(n => Bare(n).StartsWith(Bare(who), StringComparison.Ordinal)).ToList() is { Count: 1 } one)
            named = one[0];
        if (named == null)
            return (null, $"\"{who}\" adında {(machine ? "makine" : "bot")} bulunamadı. Olanlar: {string.Join(", ", names)}");
        plan.Who = named;
        return (plan, "");
    }

    /// <summary>Small letters without the Turkish marks: "gün" and "gun" are written alike on a phone.</summary>
    private static string Plain(string s) => new([.. CharacterSettings.Fold(s).Select(c => c switch { 'ç' => 'c', 'ğ' => 'g', 'ö' => 'o', 'ş' => 's', 'ü' => 'u', _ => c })]);

    private static string Bare(string s) => new([.. Plain(s).Where(char.IsLetterOrDigit)]);

    /// <summary>"9", "9.30", "09:00": minutes after midnight.</summary>
    internal static int? ClockOf(string text)
    {
        var parts = text.Trim().Split(':', '.');
        if (parts.Length is 0 or > 2 || !parts.All(p => p.Length is 1 or 2 && p.All(char.IsAsciiDigit)) || parts.Length == 2 && parts[1].Length != 2)
            return null;
        int h = int.Parse(parts[0]), m = parts.Length == 2 ? int.Parse(parts[1]) : 0;
        return h <= 23 && m <= 59 ? h * 60 + m : null;
    }

    // ── The file (this computer's own) ──

    private static readonly object Gate = new();
    public static string File => Path.Combine(ProfileStore.Directory, "planlar.json");

    /// <summary>In the order of the day. Not read (locked, broken): null, nothing is written over it.</summary>
    public static List<Plan>? Load(string? file = null)
    {
        file ??= File;
        lock (Gate)
            try
            {
                return !System.IO.File.Exists(file) ? [] : [.. (JsonSerializer.Deserialize<List<Plan>>(System.IO.File.ReadAllText(file)) ?? []).Where(p => p is { What: not null, Who: not null, At: >= 0 and < 1440 }).OrderBy(p => p.At)];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Background.Quiet("Planlar", ex);
                return null;
            }
    }

    /// <summary>The list changed and written; false: it couldn't be.</summary>
    public static bool Change(Action<List<Plan>> change, string? file = null)
    {
        file ??= File;
        lock (Gate)
        {
            if (Load(file) is not { } plans)
                return false;
            change(plans);
            try
            {
                System.IO.File.WriteAllText(file + ".yeni", JsonSerializer.Serialize(plans));
                System.IO.File.Move(file + ".yeni", file, true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Background.Quiet("Planlar", ex);
                return false;
            }
        }
    }
}
