namespace SekoBot.Bot;

/// <summary>
/// What the character earned in each five minutes (the panel's live chart): the run's counters are only added up here, so
/// it goes on over a new run and over PARDUS restarting itself. Kept a day on this computer.
/// </summary>
internal sealed class RunCurve
{
    internal const int StepMinutes = 5, KeepHours = 24;

    /// <summary>Five minutes: what came in, and what happened (deaths, levels, trips to the shop).</summary>
    public sealed class Step
    {
        public DateTime At { get; set; }
        public long Exp { get; set; }
        public int Kills { get; set; }
        public long Yang { get; set; }
        public int Deaths { get; set; }
        public int Levels { get; set; }
        public int Sales { get; set; }
    }

    /// <summary>The run's counters at a look.</summary>
    public sealed record Mark(DateTime At, long Exp, int Kills, long Yang, int Deaths, int Levels, DateTime? Shop = null);

    public List<Step> Steps { get; set; } = [];
    public Mark? Last { get; set; }
    /// <summary>The counters before they fell: PARDUS starting again shows 0 for a moment, then goes on with them.</summary>
    public Mark? Before { get; set; }

    private static readonly TimeSpan ComesBack = TimeSpan.FromMinutes(20);

    private static bool Reached(Mark now, Mark then) =>
        now.Exp >= then.Exp && now.Kills >= then.Kills && now.Yang >= then.Yang && now.Deaths >= then.Deaths && now.Levels >= then.Levels;

    internal static DateTime StepOf(DateTime at) => at.Date.AddMinutes(Math.Floor(at.TimeOfDay.TotalMinutes / StepMinutes) * StepMinutes);

    public void Note(Mark now)
    {
        var from = Last;
        if (Before is { } b && (now.At - b.At > ComesBack || Reached(now, b)))
        {
            if (now.At - b.At <= ComesBack)
                from = b;
            Before = null;
        }
        else if (from != null && !Reached(now, from))
        {
            // A new run, or this one read anew.
            Before ??= from;
            from = new Mark(now.At, 0, 0, 0, 0, 0, from.Shop);
        }
        Last = now;
        if (from == null)
            return;
        var step = Steps.LastOrDefault() is { } s && s.At == StepOf(now.At) ? s : null;
        if (step == null)
        {
            Steps.Add(step = new Step { At = StepOf(now.At) });
            Steps.RemoveAll(x => x.At < now.At.AddHours(-KeepHours) || x.At > now.At);
        }
        step.Exp += now.Exp - from.Exp;
        step.Kills += now.Kills - from.Kills;
        step.Yang += now.Yang - from.Yang;
        step.Deaths += now.Deaths - from.Deaths;
        step.Levels += now.Levels - from.Levels;
        if (now.Shop is { } shop && shop != from.Shop && (from.Shop == null || shop > from.Shop))
            step.Sales++;
    }

    /// <summary>The last <paramref name="count"/> steps up to now; a step without the bot: null.</summary>
    public Step?[] Window(DateTime now, int count)
    {
        var by = Steps.DistinctBy(s => s.At).ToDictionary(s => s.At);
        var end = StepOf(now);
        return [.. Enumerable.Range(0, count).Select(i => by.GetValueOrDefault(end.AddMinutes(-StepMinutes * (count - 1 - i))))];
    }

    private static string FileName => Path.Combine(Config.ProfileStore.Directory, "canli-grafik.json");

    public static RunCurve Load(string key) =>
        SharedFile.Update<Dictionary<string, RunCurve>>(FileName, _ => { })?.GetValueOrDefault(key) ?? new RunCurve();

    public void Save(string key)
    {
        var copy = new RunCurve { Steps = [.. Steps.Select(s => new Step { At = s.At, Exp = s.Exp, Kills = s.Kills, Yang = s.Yang, Deaths = s.Deaths, Levels = s.Levels, Sales = s.Sales })], Last = Last, Before = Before };
        Background.Forget(Task.Run(() => SharedFile.Update<Dictionary<string, RunCurve>>(FileName, all => all[key] = copy)), "Canlı grafik kaydı");
    }
}
