using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

public class FishCatchTests
{
    [Fact]
    public void TheCatchHasAWorth()
    {
        var caught = new FishCatch();
        Assert.Equal("", caught.Words());
        caught.Add(0);
        caught.Add(27803);
        caught.Add(27803);
        caught.Add(70012);
        Assert.Equal(0, caught.Worth); // no prices yet
        caught.Price(v => v == 70012 ? 500_000 : 1000);
        Assert.Equal(502_000, caught.Worth);
        var best = caught.Best(5);
        Assert.Equal((1, 500_000d), (best[0].Count, best[0].Worth));
        Assert.Equal(2, best[1].Count);
        Assert.StartsWith("≈ 502", caught.Words());
        caught.Clear();
        Assert.Equal(0, caught.Worth);
    }
}
