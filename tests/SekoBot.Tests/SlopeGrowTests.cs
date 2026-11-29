using SekoBot.Bot;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

public class SlopeGrowTests
{
    [Fact]
    public void Where_a_mountain_starts_rising_is_kept_off_a_wide_pass_stays_open()
    {
        const int n = 200;
        var h = new int[n * n];
        for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
            {
                double x = c * 30, y = r * 30;
                bool wall = x >= 2940 && x < 3060 && !(y >= 4500 && y < 5400);
                h[r * n + c] = wall ? 3000 : 1000;
            }
        var grid = new HeightGrid("t", 0, 0, 30, n, n, h);
        var bare = new SlopeMap(grid, 0);
        var grown = new SlopeMap(grid);
        Assert.False(bare.Steep(2820, 1000));   // the foot, 1.2 m off the slope
        Assert.True(grown.Steep(2820, 1000));   // now kept off
        Assert.False(grown.Steep(2600, 1000));  // farther: free
        Assert.False(grown.Steep(3000, 4950));  // the middle of the 9 m pass
        Assert.True(grown.SteepCells > bare.SteepCells);
    }
}
