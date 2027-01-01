using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

/// <summary>No new fight while the HP key is empty and can be filled; never waited for long.</summary>
public class EmptyKeyHoldTests
{
    private static TimeSpan T(double s) => TimeSpan.FromSeconds(s);

    [Fact]
    public void An_empty_key_is_waited_for_but_not_the_blink_between_two_stacks()
    {
        var hold = new EmptyKeyHold();
        Assert.False(hold.Tick(T(10), T(10), true));
        Assert.True(hold.Tick(T(10.6), T(10), true));
        Assert.True(hold.Tick(T(14), T(10), true));
        Assert.False(hold.Tick(T(15), null, true)); // filled
    }

    [Fact]
    public void Nothing_to_put_on_the_key_or_a_try_just_failed_isnt_waited_for() =>
        Assert.False(new EmptyKeyHold().Tick(T(20), T(10), false));

    [Fact]
    public void It_fights_on_when_the_filling_cant_start_and_waits_again_after_the_next_try()
    {
        var hold = new EmptyKeyHold();
        Assert.True(hold.Tick(T(11), T(10), true));
        Assert.True(hold.Tick(T(30), T(10), true));
        Assert.False(hold.Tick(T(31), T(10), true));
        Assert.False(hold.Tick(T(60), T(10), true)); // not again for the same empty key
        hold.Reset();
        Assert.True(hold.Tick(T(61), T(10), true));
    }

    [Fact]
    public void A_failed_filling_is_tried_again_soon_and_the_log_says_when()
    {
        Assert.Equal("1 dakika", BotEngine.WaitWords(BotEngine.RefillPauseFor(1)));
        Assert.Equal("3 dakika", BotEngine.WaitWords(BotEngine.RefillPauseFor(2)));
        Assert.Equal("10 dakika", BotEngine.WaitWords(BotEngine.RefillPauseFor(3)));
        Assert.Equal("10 saniye", BotEngine.WaitWords(BotEngine.RefillPauseAfterHit));
    }
}
