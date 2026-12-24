using System.Diagnostics;

namespace SekoBot.Bot;

/// <summary>Which of PARDUS' own jobs take the time (told in the "🖥 Yük" line, <see cref="LoadMeter"/>): guessing at it led to
/// speeding up what cost nothing. A job's time holds what it waited for the processor too.</summary>
internal static class WorkShare
{
    private static readonly Dictionary<string, (long Ticks, long Bytes)> Spent = [];

    /// <summary>A job begins (on the thread it ends on).</summary>
    public static (long At, long Bytes) Begin() => (Stopwatch.GetTimestamp(), GC.GetAllocatedBytesForCurrentThread());

    public static void Add(string job, (long At, long Bytes) since)
    {
        var now = Begin();
        lock (Spent)
        {
            var had = Spent.GetValueOrDefault(job);
            Spent[job] = (had.Ticks + now.At - since.At, had.Bytes + Math.Max(0, now.Bytes - since.Bytes));
        }
    }

    /// <summary>What was spent since the last time this was asked, the most first.</summary>
    public static List<(string Job, TimeSpan Time, long Bytes)> Take()
    {
        lock (Spent)
        {
            var all = Spent.Select(s => (s.Key, Stopwatch.GetElapsedTime(0, s.Value.Ticks), s.Value.Bytes)).OrderByDescending(s => s.Item2).ToList();
            Spent.Clear();
            return all;
        }
    }

    /// <summary>"karar 18/0,4, bellek 12/1,3": thousandths of a second of each second / megabytes set aside a second.</summary>
    internal static string Line(IEnumerable<(string Job, TimeSpan Time, long Bytes)> jobs, TimeSpan over) => over <= TimeSpan.Zero ? ""
        : string.Join(", ", jobs.Select(j => (j.Job, Ms: j.Time.TotalMilliseconds / over.TotalSeconds, Mb: j.Bytes / 1048576d / over.TotalSeconds)).Where(j => j.Ms >= 0.5).Take(10)
            .Select(j => $"{j.Job} {j.Ms:0.#}/{j.Mb:0.#}"));
}
