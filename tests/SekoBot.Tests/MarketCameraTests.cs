using SekoBot.Bot;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

public class MarketCameraTests
{
    [Fact]
    public void FromAboveIsFineTurnedOrCloseIsNot()
    {
        var me = new Vec3(1000, 1000, 0);
        Assert.False(BotEngine.MarketCameraOff(new CameraView(new Vec3(1000, 1180, 1200), -81, 0, 0, 90), me));
        Assert.True(BotEngine.MarketCameraOff(new CameraView(new Vec3(1000, 1180, 1200), -40, 0, 0, 90), me));
        Assert.True(BotEngine.MarketCameraOff(new CameraView(new Vec3(1000, 1050, 400), -81, 0, 0, 90), me));
    }
}
