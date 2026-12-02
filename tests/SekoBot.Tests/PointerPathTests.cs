using SekoBot.Input;
using Xunit;

namespace SekoBot.Tests;

public class PointerPathTests
{
    [Fact]
    public void Curves_vary_but_finish_on_the_selected_pixel()
    {
        Point start = new(-1280, -100), end = new(700, 425);
        var first = PointerPath.Between(start, end, new Random(1)).ToArray();
        var second = PointerPath.Between(start, end, new Random(2)).ToArray();
        Assert.Equal(end, first[^1]);
        Assert.Equal(end, second[^1]);
        Assert.False(first.SequenceEqual(second));
        Assert.DoesNotContain(end, first.SkipLast(1));
        Assert.InRange(first.Length, 2, 32);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, -1)]
    public void Nearby_points_need_no_detour(int x, int y)
    {
        var end = new Point(x, y);
        Assert.Equal(end, Assert.Single(PointerPath.Between(Point.Empty, end, new Random(1))));
    }
}
