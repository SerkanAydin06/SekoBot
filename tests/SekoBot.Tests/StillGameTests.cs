using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

public class StillGameTests
{
    [Fact]
    public void A_game_that_draws_nothing_is_told_once_while_the_bot_works()
    {
        var still = new StillGame();
        Assert.False(still.Tick(30_000, true));
        Assert.False(still.Tick(61_000, false));
        Assert.True(still.Tick(63_000, true));
        Assert.False(still.Tick(65_000, true));
        Assert.False(still.Tick(200, true));
        Assert.True(still.Tick(60_000, true));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(59_000, true)]
    [InlineData(61_000, false)]
    [InlineData(44 * 60_000, false)]
    [InlineData(61 * 60_000, true)]
    public void An_accounts_turn_waits_while_the_game_stands_but_not_for_ever(double stillMs, bool counts) =>
        Assert.Equal(counts, StillGame.Plays(stillMs));
}
