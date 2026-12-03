using SekoBot.Input;
using Xunit;

namespace SekoBot.Tests;

public class InputTests
{
    private const ushort SpaceScan = 0x39;

    [Fact]
    public async Task Memory_gap_discards_old_and_suspended_commands_before_running_new_ones()
    {
        using var entered = new ManualResetEventSlim();
        using var resumeWorker = new ManualResetEventSlim();
        var messages = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var input = new InputExecutor(new(0, 0, "", 0, 0, false), true, message =>
        {
            messages.Enqueue(message);
            if (message.Contains("first"))
            {
                entered.Set();
                resumeWorker.Wait(TimeSpan.FromSeconds(5));
            }
        }, () => null, () => null, _ => { }, _ => { });
        Task Submit(string label)
        {
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            input.Enqueue(new SekoBot.Bot.NoteAction(label) { Completion = done });
            return done.Task;
        }
        var first = Submit("first");
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
        var stale = Submit("stale");
        input.SuspendInput();
        var skipped = Submit("gap");
        input.ResumeInput();
        var fresh = Submit("fresh");
        resumeWorker.Set();
        await Task.WhenAll(first, stale, skipped, fresh).WaitAsync(TimeSpan.FromSeconds(5));
        // Dispose joins the worker after the completion has been signalled but before checking its log.
        input.Dispose();
        Assert.Contains(messages, line => line.Contains("fresh"));
        Assert.DoesNotContain(messages, line => line.Contains("stale") || line.Contains("gap"));
    }

    [Fact]
    public void Key_down_message_carries_scan_code_and_no_previous_state()
    {
        long l = InputExecutor.KeyMessageLParam(SpaceScan, extended: false, down: true, repeat: false);
        Assert.Equal(1, l & 0xFFFF);                 // repeat count
        Assert.Equal(SpaceScan, (l >> 16) & 0xFF);  // scan code
        Assert.Equal(0, (l >> 24) & 1);             // not extended
        Assert.Equal(0, (l >> 30) & 1);             // was up before
        Assert.Equal(0, (l >> 31) & 1);             // pressing
    }

    [Fact]
    public void Held_key_repeat_marks_previous_state_down()
    {
        long l = InputExecutor.KeyMessageLParam(SpaceScan, extended: false, down: true, repeat: true);
        Assert.Equal(1, (l >> 30) & 1);
        Assert.Equal(0, (l >> 31) & 1);
    }

    [Fact]
    public void Key_up_message_sets_previous_state_and_transition()
    {
        long l = InputExecutor.KeyMessageLParam(SpaceScan, extended: true, down: false, repeat: false);
        Assert.Equal(1, (l >> 24) & 1);
        Assert.Equal(1, (l >> 30) & 1);
        Assert.Equal(1, (l >> 31) & 1);
        Assert.Equal(SpaceScan, (l >> 16) & 0xFF);
    }
}
