using SekoBot.Bot;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

public class PvpClosedTests
{
    private static OtherPlayer Pl(int empire, int pvp) => new("A", false, default, Empire: empire, PvpMode: pvp);

    [Fact]
    public void SameKingdomTurnedPvpOff_IsLeft() => Assert.True(BotEngine.PvpClosed(Pl(1, 0), 1, wasOn: true));

    [Fact]
    public void PvpStillOn_IsFought() => Assert.False(BotEngine.PvpClosed(Pl(1, 2), 1, wasOn: true));

    [Fact]
    public void NeverSeenOn_IsFoughtAsBefore() => Assert.False(BotEngine.PvpClosed(Pl(1, 0), 1, wasOn: false));

    [Fact]
    public void OtherKingdom_AlwaysFought() => Assert.False(BotEngine.PvpClosed(Pl(2, 0), 1, wasOn: true));
}
