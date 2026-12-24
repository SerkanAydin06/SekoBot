using System.Diagnostics;

namespace SekoBot;

/// <summary>
/// Work started in the background and not waited for ("fire and forget"). A task nobody awaits swallows its error: the
/// work just stops, with no word in the log (seen: the Telegram command loop could end this way and never come back).
/// Everything started here has its error written to the log (the full error, with where it happened, to the log file),
/// and a long-running loop is started again after a short, growing pause.
/// </summary>
internal static class Background
{
    /// <summary>A looping job that ran this long before it failed is taken as healthy: its next pause starts short again.</summary>
    internal static readonly TimeSpan HealthyRun = TimeSpan.FromMinutes(5);
    internal static readonly TimeSpan FirstPause = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan LongestPause = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Where a problem is told: <see cref="Config.Trouble"/> (the window's log; kept until the window listens, the
    /// same line at most once every 10 minutes). May be called from any thread. Tests put their own here.
    /// </summary>
    internal static Action<string>? Report { get; set; } = line => Config.Trouble.Tell(line);

    /// <summary>Where the whole error is written (the log file; tests put their own here).</summary>
    internal static Action<string> Detail { get; set; } = UI.LogFile.Append;

    /// <summary>Watches a task that is not waited for: an error it ends with is reported (a cancel is not an error).</summary>
    public static void Forget(Task task, string what)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (task.IsCompletedSuccessfully)
            return;
        task.ContinueWith(static (t, state) => Fault((string)state!, t.Exception!.GetBaseException()), what,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary><see cref="Task.Run(Func{Task})"/> with its error reported (see <see cref="Forget"/>).</summary>
    public static void Run(Func<Task> work, string what) => Forget(Task.Run(work), what);

    /// <summary>
    /// Keeps a loop going until <paramref name="cancel"/> is set: when it fails it is reported and started again, after
    /// a pause that doubles each time (5 s … 5 min) and starts short again once the loop has run well for a while.
    /// The loop returning on its own (not by an error) ends the watch. Each start runs on the caller's context (a loop
    /// started from the window keeps working on the window's thread after a restart, too).
    /// </summary>
    public static async Task SuperviseAsync(Func<CancellationToken, Task> loop, string what, CancellationToken cancel,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        ArgumentNullException.ThrowIfNull(loop);
        delay ??= Task.Delay;
        TimeSpan pause = FirstPause;
        while (!cancel.IsCancellationRequested)
        {
            long started = Stopwatch.GetTimestamp();
            try
            {
                await loop(cancel);
                return;
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                if (Stopwatch.GetElapsedTime(started) >= HealthyRun)
                    pause = FirstPause;
                Fault(what, ex, $"{(int)pause.TotalSeconds} sn sonra yeniden başlatılıyor");
            }
            try
            {
                await delay(pause, cancel);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            pause = NextPause(pause);
        }
    }

    /// <summary>
    /// Waits (at most <paramref name="timeout"/>) for a job being shut down. Its ending by the cancel it was given is
    /// the normal end; any other error it ended with is told (it used to be swallowed by an empty <c>catch</c>).
    /// </summary>
    /// <returns>True when the job has ended within the time.</returns>
    public static bool WaitToEnd(Task? task, TimeSpan timeout, string what)
    {
        if (task == null)
            return true;
        try
        {
            return task.Wait(timeout);
        }
        catch (AggregateException ex)
        {
            var errors = ex.Flatten().InnerExceptions.Where(e => e is not OperationCanceledException).ToList();
            if (errors.Count > 0)
                Fault(what, errors.Count == 1 ? errors[0] : new AggregateException(errors));
            return true;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    /// <summary>The same error of the same step told at most this often (a 400 ms timer would fill the log).</summary>
    internal static readonly TimeSpan StepRepeat = TimeSpan.FromMinutes(10);
    private static readonly Dictionary<string, DateTime> StepToldAt = [];

    /// <summary>
    /// One step of a repeating job (a timer's tick) run so that its error does not end PARDUS: it is told (the same
    /// error of the same step at most every 10 minutes) and the other steps, and the next tick, still run. An error
    /// in a timer used to close PARDUS; the watchdog opened it again, but gave up after three times in half an hour.
    /// </summary>
    /// <returns>Whether the step ran through.</returns>
    public static bool Step(string what, Action step)
    {
        long from = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            step();
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StepFailed(what, ex, DateTime.UtcNow);
            return false;
        }
        finally { Bot.WorkShare.Add(what, from); }
    }

    /// <summary><see cref="Step"/> for a step that waits (an async timer handler: its error would close PARDUS).</summary>
    public static async Task<bool> StepAsync(string what, Func<Task> step)
    {
        try
        {
            // (Only until its first wait: what comes after is the jobs' own.)
            long from = System.Diagnostics.Stopwatch.GetTimestamp();
            var running = step();
            Bot.WorkShare.Add(what, from);
            await running;
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StepFailed(what, ex, DateTime.UtcNow);
            return false;
        }
    }

    internal static void StepFailed(string what, Exception ex, DateTime now)
    {
        string kind = $"{what}|{ex.GetType().FullName}|{ex.TargetSite?.Name}|{ex.Message}";
        lock (StepToldAt)
        {
            if (StepToldAt.TryGetValue(kind, out var at) && now - at < StepRepeat)
                return;
            StepToldAt[kind] = now;
        }
        Fault(what, ex, "PARDUS çalışmaya devam ediyor");
    }

    internal static TimeSpan NextPause(TimeSpan pause) =>
        pause * 2 < LongestPause ? pause * 2 : LongestPause;

    /// <summary>
    /// A problem that changes nothing for the user (a cosmetic setting Windows refused, a clean-up that failed while
    /// closing): kept in the log file only, for when something has to be looked into, never shown in the window.
    /// </summary>
    public static void Quiet(string what, Exception ex) =>
        Detail($"[{DateTime.Now:HH:mm:ss}] (sessiz) {what}: {ex}{Environment.NewLine}");

    /// <summary>The short line for the log window.</summary>
    internal static string Describe(string what, Exception ex, string? then = null) =>
        $"{what} beklenmedik bir hatayla durdu ({ex.GetType().Name}: {ex.Message})" + (then != null ? $"; {then}." : ".");

    /// <summary>A problem told: the short line to the log, the whole error (where it happened) to the log file.</summary>
    internal static void Fault(string what, Exception ex, string? then = null)
    {
        string line = Describe(what, ex, then);
        // The log window writes its own lines to the file too: here only what it does not have (the whole error).
        var report = Report;
        bool told = false;
        if (report != null)
        {
            try
            {
                report(line);
                told = true;
            }
            catch (Exception reportError) when (reportError is InvalidOperationException or ObjectDisposedException)
            {
                // The window is closing: the line goes to the file below.
            }
        }
        string stamp = $"[{DateTime.Now:HH:mm:ss}] ";
        // The heading is repeated here: the window's line may have been held back (the same one told within 10 minutes).
        Detail((told ? "" : stamp + line + Environment.NewLine) + stamp + $"Ayrıntı ({what}): " + ex + Environment.NewLine);
    }
}
