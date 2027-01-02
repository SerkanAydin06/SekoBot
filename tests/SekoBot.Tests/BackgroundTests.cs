using Xunit;

namespace SekoBot.Tests;

/// <summary>Work not waited for: its error is told, never lost, and a loop that fails is started again.</summary>
[Collection("Background")]
public sealed class BackgroundTests : IDisposable
{
    private readonly List<string> _told = [];
    private readonly List<string> _details = [];
    private readonly Action<string>? _reportBefore = Background.Report;
    private readonly Action<string> _detailBefore = Background.Detail;

    public BackgroundTests()
    {
        Background.Report = line => { lock (_told) _told.Add(line); };
        Background.Detail = text => { lock (_details) _details.Add(text); };
    }

    public void Dispose()
    {
        Background.Report = _reportBefore;
        Background.Detail = _detailBefore;
    }

    private static Task NoPause(TimeSpan _, CancellationToken cancel) =>
        cancel.IsCancellationRequested ? Task.FromCanceled(cancel) : Task.CompletedTask;

    [Fact]
    public async Task A_failed_task_is_told_with_its_name()
    {
        var failed = Task.FromException(new InvalidOperationException("bozuk"));
        Background.Forget(failed, "Deneme işi");
        await Task.Delay(50);
        string line = Assert.Single(_told);
        Assert.Contains("Deneme işi", line);
        Assert.Contains("bozuk", line);
        // The file's detail names the job too (the window's line may have been held back as a repeat).
        Assert.Contains(_details, d => d.Contains("Deneme işi") && d.Contains(nameof(InvalidOperationException)));
    }

    [Fact]
    public async Task A_cancelled_or_finished_task_is_not_an_error()
    {
        Background.Forget(Task.FromCanceled(new CancellationToken(true)), "İptal");
        Background.Forget(Task.CompletedTask, "Bitti");
        await Task.Delay(50);
        // Only what these two would say: tests running beside this one write here too (seen: a broken plan file's).
        Assert.DoesNotContain(_told.Concat(_details).ToList(), line => line.Contains("İptal") || line.Contains("Bitti"));
    }

    [Fact]
    public async Task A_failing_loop_is_started_again_until_it_ends_well()
    {
        int runs = 0;
        await Background.SuperviseAsync(_ =>
        {
            runs++;
            return runs < 3 ? throw new InvalidDataException("tekrar") : Task.CompletedTask;
        }, "Döngü", CancellationToken.None, NoPause);
        Assert.Equal(3, runs);
        Assert.Equal(2, _told.Count);
        Assert.All(_told, line => Assert.Contains("yeniden başlatılıyor", line));
    }

    [Fact]
    public async Task A_cancel_ends_the_watch_without_an_error()
    {
        using var cts = new CancellationTokenSource();
        int runs = 0;
        await Background.SuperviseAsync(token =>
        {
            runs++;
            cts.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }, "Döngü", cts.Token, NoPause);
        Assert.Equal(1, runs);
        Assert.Empty(_told);
    }

    [Fact]
    public async Task The_pause_after_a_failure_grows_but_has_a_limit()
    {
        var pauses = new List<TimeSpan>();
        int runs = 0;
        await Background.SuperviseAsync(_ =>
            ++runs <= 10 ? throw new InvalidOperationException() : Task.CompletedTask,
            "Döngü", CancellationToken.None, (pause, _) => { pauses.Add(pause); return Task.CompletedTask; });
        Assert.Equal(Background.FirstPause, pauses[0]);
        Assert.Equal(Background.FirstPause * 2, pauses[1]);
        Assert.Equal(Background.LongestPause, pauses[^1]);
        Assert.All(pauses, p => Assert.True(p <= Background.LongestPause));
    }

    [Fact]
    public void A_window_that_is_closing_does_not_lose_the_error()
    {
        Background.Report = _ => throw new ObjectDisposedException("MainForm");
        Background.Fault("İş", new TimeoutException("geç"));
        string detail = Assert.Single(_details);
        Assert.Contains("İş beklenmedik bir hatayla durdu", detail);
        Assert.Contains(nameof(TimeoutException), detail);
    }

    [Fact]
    public void Shutting_down_a_cancelled_job_is_not_an_error()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var job = Task.Run(() => cts.Token.ThrowIfCancellationRequested());
        Assert.True(Background.WaitToEnd(job, TimeSpan.FromSeconds(5), "İş"));
        Assert.Empty(_told);
    }

    [Fact]
    public void Shutting_down_a_job_that_failed_tells_its_error()
    {
        var job = Task.Run(() => throw new IOException("disk dolu"));
        Assert.True(Background.WaitToEnd(job, TimeSpan.FromSeconds(5), "Kayıt yazıcısı"));
        string line = Assert.Single(_told);
        Assert.Contains("Kayıt yazıcısı", line);
        Assert.Contains("disk dolu", line);
    }

    [Fact]
    public void A_job_that_does_not_end_in_time_is_reported_as_still_going()
    {
        var never = new TaskCompletionSource();
        Assert.False(Background.WaitToEnd(never.Task, TimeSpan.FromMilliseconds(20), "İş"));
        Assert.True(Background.WaitToEnd(null, TimeSpan.Zero, "Yok"));
    }

    [Fact]
    public void A_failing_step_is_told_and_the_tick_goes_on()
    {
        string what = "Adım-" + Guid.NewGuid().ToString("N");
        bool next = false;
        Assert.False(Background.Step(what, () => throw new InvalidOperationException("bozuk")));
        Assert.True(Background.Step(what + "-sonraki", () => next = true));
        Assert.True(next);
        string line = Assert.Single(_told);
        Assert.Contains(what, line);
        Assert.Contains("devam ediyor", line);
    }

    [Fact]
    public void The_same_step_error_is_told_at_most_every_ten_minutes()
    {
        string what = "Zamanlayıcı-" + Guid.NewGuid().ToString("N");
        var at = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
        var error = new InvalidOperationException("aynı");
        for (int i = 0; i < 50; i++)
            Background.StepFailed(what, error, at.AddMilliseconds(400 * i));
        Assert.Single(_told);
        Assert.Single(_details);
        Background.StepFailed(what, error, at + Background.StepRepeat);
        Assert.Equal(2, _told.Count);
        // Another error of the same step is news at once.
        Background.StepFailed(what, new InvalidOperationException("başka"), at.AddSeconds(1));
        Assert.Equal(3, _told.Count);
    }

    [Fact]
    public async Task A_failing_async_step_does_not_throw_out_of_its_timer()
    {
        string what = "Async-" + Guid.NewGuid().ToString("N");
        bool ran = await Background.StepAsync(what, async () =>
        {
            await Task.Yield();
            throw new IOException("disk");
        });
        Assert.False(ran);
        Assert.Contains("disk", Assert.Single(_told));
    }
}
