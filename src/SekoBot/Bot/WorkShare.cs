using System.Diagnostics;

namespace SekoBot.Bot;

/// <summary>Which of PARDUS' own jobs take the time (told in the "🖥 Yük" line, <see cref="LoadMeter"/>): guessing at it led to
/// speeding up what cost nothing. A job's time holds what it waited for the processor too.</summary>
internal static class WorkShare
{
    private static readonly Dictionary<string, long> Spent = [];

    public static void Add(string job, long since)
    {
        long ticks = Stopwatch.GetTimestamp() - since;
        lock (Spent)
            Spent[job] = Spent.GetValueOrDefault(job) + ticks;
    }

    /// <summary>What was spent since the last time this was asked, the most first.</summary>
    public static List<(string Job, TimeSpan Time)> Take()
    {
        lock (Spent)
        {
            var all = Spent.Select(s => (s.Key, Stopwatch.GetElapsedTime(0, s.Value))).OrderByDescending(s => s.Item2).ToList();
            Spent.Clear();
            return all;
        }
    }

    /// <summary>"karar 18, bellek 12, yan panel 9 ms": thousandths of a second of each second.</summary>
    internal static string Line(IEnumerable<(string Job, TimeSpan Time)> jobs, TimeSpan over) => over <= TimeSpan.Zero ? ""
        : string.Join(", ", jobs.Select(j => (j.Job, Ms: j.Time.TotalMilliseconds / over.TotalSeconds)).Where(j => j.Ms >= 0.5).Take(8)
            .Select(j => $"{j.Job} {j.Ms:0.#}"));
}
