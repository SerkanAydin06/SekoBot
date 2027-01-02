using SekoBot.Bot;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

/// <summary>2027-01-02 18:19: the camera caught on the roof of Tuva's gate held BigBoshy for 50 s, until the user stopped the bot.</summary>
public class CameraCaughtTests
{
    private static readonly Vec3 Gate = new(18340, 26670, 615);

    [Fact]
    public void AStepBackThatMovesNothingIsNoWall()
    {
        Assert.True(BotEngine.HeldFast(Gate, Gate));
        Assert.False(BotEngine.HeldFast(Gate, new Vec3(18340, 26570, 615)));
    }

    [Theory]
    [InlineData(3, 1, 0, false)] // once may be chance
    [InlineData(5, 2, 0, true)]
    [InlineData(5, 0, 0, false)] // a wall: it can step back
    [InlineData(20, 0, 0, true)] // the last resort, as before
    [InlineData(2, 1, 1, true)]  // caught again 2 m on
    [InlineData(40, 9, 6, false)]
    public void TheCameraIsMovedAsSoonAsNothingElseCanHelp(double still, int fast, int tries, bool due) =>
        Assert.Equal(due, BotEngine.CameraDue(TimeSpan.FromSeconds(still), fast, tries));
}
