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
}
