using System.Text.Json;
using SekoBot.Config;

namespace SekoBot.Bot;

/// <summary>Something a character is to reach: a level, or an amount of yang on it.</summary>
internal sealed class Goal
{
    public string Name { get; set; } = "";
    /// <summary>Yang; else a level.</summary>
    public bool Yang { get; set; }
    public long Target { get; set; }
    public DateTime SetAt { get; set; }
    /// <summary>What was missing when it was first looked at (experience or yang); null: not known yet.</summary>
    public double? Start { get; set; }
    public DateTime? ReachedAt { get; set; }
    /// <summary>What the character was when its bot last told: its status goes when it leaves the game (two accounts taking
    /// turns: one of them always waits), and how far it is went with it.</summary>
    public GoalNow? Last { get; set; }

    public bool Same(Goal other) => Name == other.Name && Yang == other.Yang && Target == other.Target;
}

/// <summary>What a character is now, as its bot last told.</summary>
/// <param name="Exp">In the level so far, and <paramref name="Left"/> to the next one; null: its PARDUS doesn't tell yet.</param>
internal sealed record GoalNow(int Level, long? Money, long? Exp, long? Left);

/// <summary>
/// The goals set in "Analiz → Hedefler", kept beside the logs on the computer that shows every bot (tum-gunlukler\hedefler.json):
/// how far they are, and when they'd be reached at the speed of the last hours farmed. The whole experience of each level is
/// learned from the bots (tum-gunlukler\seviye-exp.json); a level none has been in is guessed from the ones before.
/// </summary>
internal static class Goals
{
    public const string FileName = "hedefler.json", LevelsFile = "seviye-exp.json";
    /// <summary>The speed: of the last this many minutes farmed, within this many days.</summary>
    internal const double SpeedMinutes = 12 * 60, SpeedDays = 14, LeastMinutes = 30;
    private const double UsualStep = 1.2;

    /// <param name="Missing">Experience or yang still to earn; null: not known.</param>
    /// <param name="Guessed">Levels no bot has been in yet are in it.</param>
    /// <param name="PerHour">Earned in an hour of farming; null: too little farmed lately.</param>
    /// <param name="Away">Not in the game now: <paramref name="Now"/> is what it was when last there.</param>
    internal sealed record State(Goal Goal, GoalNow? Now, double? Missing, bool Guessed, double? PerHour, bool Away = false)
    {
        public bool Reached => Goal.ReachedAt != null;
        /// <summary>0–1.</summary>
        public double? Done => Reached ? 1 : Missing is { } m && Goal.Start is > 0 and var s ? Math.Clamp(1 - m / s, 0, 1) : null;
        /// <summary>Hours of farming left; null: can't be told.</summary>
        public double? Hours => !Reached && Missing is { } m && PerHour is > 0 and var p ? m / p : null;
    }

    public static List<Goal> Load(string folder) => Read<List<Goal>>(Path.Combine(folder, FileName)) ?? [];

    public static void Add(string folder, Goal goal) => SharedFile.Update<List<Goal>>(Path.Combine(folder, FileName), all => { all.RemoveAll(goal.Same); all.Add(goal); });

    public static void Remove(string folder, Goal goal) => SharedFile.Update<List<Goal>>(Path.Combine(folder, FileName), all => all.RemoveAll(goal.Same));

    internal static Dictionary<int, long> Levels(string folder) => Read<Dictionary<int, long>>(Path.Combine(folder, LevelsFile)) ?? [];

    private static readonly Dictionary<(string Folder, int Level), long> Known = [];

    /// <summary>A bot told its experience: the level's whole length is kept.</summary>
    public static void Learn(string folder, int level, long exp, long left)
    {
        long whole = exp + left;
        if (level <= 0 || exp < 0 || left <= 0)
            return;
        lock (Known)
        {
            // At a level up the level and the experience change a moment apart: only a length told twice counts.
            bool twice = Known.TryGetValue((folder, level), out long had) && had == whole;
            Known[(folder, level)] = whole;
            if (!twice || Levels(folder).GetValueOrDefault(level) == whole)
                return;
        }
        SharedFile.Update<Dictionary<int, long>>(Path.Combine(folder, LevelsFile), all => all[level] = whole);
    }

    /// <summary>The whole experience of a level; one nobody was in: grown on from the nearest below it.</summary>
    internal static (double Exp, bool Guessed) LengthOf(int level, IReadOnlyDictionary<int, long> known)
    {
        if (known.TryGetValue(level, out long exact))
            return (exact, false);
        var below = known.Where(k => k.Key < level && k.Value > 0).OrderByDescending(k => k.Key).ToList();
        if (below.Count == 0)
            return (0, true);
        // Each level is longer than the one before by about the same share: of the levels known, within reason.
        double step = below.Count > 1 && below[0].Key - below[^1].Key is > 0 and var apart
            ? Math.Clamp(Math.Pow((double)below[0].Value / below[^1].Value, 1.0 / apart), 1.05, 1.4) : UsualStep;
        return (below[0].Value * Math.Pow(step, level - below[0].Key), true);
    }

    internal static (double? Missing, bool Guessed) Missing(Goal goal, GoalNow? now, IReadOnlyDictionary<int, long> levels)
    {
        if (now == null)
            return (null, false);
        if (goal.Yang)
            return (now.Money is long money ? Math.Max(0, goal.Target - money) : null, false);
        if (now.Level >= goal.Target)
            return (0, false);
        if (now.Level <= 0 || now.Left is not long left || now.Exp is not long exp)
            return (null, false);
        // The level the character is in is known now, whatever was learned.
        var known = new Dictionary<int, long>(levels) { [now.Level] = exp + left };
        double all = left;
        bool guessed = false;
        for (int l = now.Level + 1; l < goal.Target; l++)
        {
            var (length, guess) = LengthOf(l, known);
            all += length;
            guessed |= guess;
        }
        return (all, guessed);
    }

    /// <summary>What an hour of farming brings, over the last hours farmed. Yang: what the character really had more of (potions and
    /// purchases taken off), where its money is known for long enough; else what it earned.</summary>
    internal static double? PerHour(bool yang, IReadOnlyList<GrowthHour> hours, DateTime now)
    {
        double farm = 0, sum = 0, paired = 0, grew = 0;
        for (int i = hours.Count - 1; i >= 0 && farm < SpeedMinutes && hours[i].At > now.AddDays(-SpeedDays); i--)
        {
            var h = hours[i];
            if (h.Farm <= 0)
                continue;
            farm += h.Farm;
            sum += yang ? h.Yang : h.Exp;
            if (i > 0 && hours[i - 1].At == h.At.AddHours(-1) && h.Money is long after && hours[i - 1].Money is long before)
                (paired, grew) = (paired + h.Farm, grew + after - before);
        }
        if (farm < LeastMinutes)
            return null;
        return yang && paired >= 180 ? grew / (paired / 60) : sum / (farm / 60);
    }

    /// <summary>Every goal's state (the unreached first, the nearest one on top).</summary>
    public static List<State> Of(IEnumerable<Goal> goals, IReadOnlyDictionary<string, GoalNow> now, IReadOnlyDictionary<string, Growth> growth, IReadOnlyDictionary<int, long> levels, DateTime at) =>
        [.. goals.Select(g =>
            {
                bool away = !now.TryGetValue(g.Name, out var there);
                there ??= g.Last;
                var (missing, guessed) = Missing(g, there, levels);
                return new State(g, there, missing, guessed, growth.GetValueOrDefault(g.Name) is { } h ? PerHour(g.Yang, h.Hours, at) : null, away);
            }).OrderBy(s => s.Reached).ThenBy(s => s.Reached ? -s.Goal.ReachedAt!.Value.Ticks : 0).ThenBy(s => s.Hours ?? double.MaxValue)];

    /// <summary>The characters as their bots last told.</summary>
    public static Dictionary<string, GoalNow> Now(string folder)
    {
        var all = new Dictionary<string, GoalNow>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(folder))
            foreach (string file in Directory.EnumerateFiles(folder, "*" + UI.AllLogs.StatusEnd))
                if (Read<UI.BotCard>(file) is { } card && card.Level > 0)
                    all[Path.GetFileName(file)[..^UI.AllLogs.StatusEnd.Length]] = new(card.Level, card.Money, card.LevelExp, card.LevelLeft);
        return all;
    }

    /// <summary>Once a minute: notes where each goal began, what its character is now, and those reached now.</summary>
    /// <returns>What to tell the user.</returns>
    public static List<string> Tick(string folder, DateTime at)
    {
        var goals = Load(folder).Where(g => g.ReachedAt == null).ToList();
        if (goals.Count == 0)
            return [];
        var (now, levels) = (Now(folder), Levels(folder));
        var tell = new List<string>();
        foreach (var goal in goals)
        {
            var there = now.GetValueOrDefault(goal.Name);
            var (missing, _) = Missing(goal, there, levels);
            if (missing is not { } m || m > 0 && goal.Start != null && there == goal.Last)
                continue;
            SharedFile.Update<List<Goal>>(Path.Combine(folder, FileName), all =>
            {
                if (all.Find(goal.Same) is not { ReachedAt: null } kept)
                    return;
                kept.Start ??= m;
                kept.Last = there;
                if (m > 0)
                    return;
                kept.ReachedAt = at;
                var took = at - kept.SetAt;
                tell.Add($"🏁 Hedefe varıldı: {kept.Name} {Words(kept)}" + (took.TotalMinutes >= 10 ? $" ({UI.InsightForm.Span(took.TotalMinutes)} sürdü)." : "."));
            });
        }
        return tell;
    }

    internal static string Words(Goal goal) => goal.Yang ? $"{goal.Target.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("tr-TR"))} yang" : $"{goal.Target}. seviye";

    private static T? Read<T>(string path) where T : class
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
}
