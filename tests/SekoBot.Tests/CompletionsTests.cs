using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The bot's tick reads an action's outcome without ever waiting or throwing.</summary>
public class CompletionsTests
{
    private static TaskCompletionSource<bool> New() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Fact]
    public void An_action_still_going_has_not_ended_and_is_not_sent()
    {
        var c = New();
        Assert.False(c.Ended());
        Assert.False(c.Sent());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_action_that_ended_tells_whether_it_was_sent(bool sent)
    {
        var c = New();
        c.SetResult(sent);
        Assert.True(c.Ended());
        Assert.Equal(sent, c.Sent());
    }

    [Fact]
    public void A_failed_action_counts_as_not_sent_instead_of_throwing()
    {
        var c = New();
        c.SetException(new InvalidOperationException("sürücü yok"));
        Assert.True(c.Ended());
        Assert.False(c.Sent());
    }

    [Fact]
    public void A_cancelled_action_counts_as_not_sent_instead_of_throwing()
    {
        var c = New();
        c.SetCanceled();
        Assert.True(c.Ended());
        Assert.False(c.Sent());
    }
}
