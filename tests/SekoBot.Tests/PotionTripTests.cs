using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

/// <summary>A potion that couldn't be bought isn't walked for again and again (2026-12-01: three trips in 15 minutes).</summary>
public class PotionTripTests
{
    private static readonly DateTime At = new(2026, 12, 1, 18, 20, 0);

    [Fact]
    public void A_potion_not_bought_waits_an_hour()
    {
        Assert.True(BotEngine.StillCouldntBuy(At, 7_000, 7_000, At.AddMinutes(15)));
        Assert.True(BotEngine.StillCouldntBuy(At, 7_000, 9_000, At.AddMinutes(59)));
        Assert.False(BotEngine.StillCouldntBuy(At, 7_000, 7_000, At.AddMinutes(61)));
    }

    [Fact]
    public void More_yang_makes_it_worth_a_try_sooner()
    {
        Assert.False(BotEngine.StillCouldntBuy(At, 7_000, 17_000, At.AddMinutes(10)));
        Assert.True(BotEngine.StillCouldntBuy(At, 100_000, 140_000, At.AddMinutes(10)));
        Assert.False(BotEngine.StillCouldntBuy(At, 100_000, 150_000, At.AddMinutes(10)));
    }
}
