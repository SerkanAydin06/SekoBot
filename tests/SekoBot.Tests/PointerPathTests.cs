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
    [InlineData(12)]
    [InlineData(100)]
    [InlineData(1800)]
    public void Progress_toward_a_target_stays_ordered_and_bounded(int distance)
    {
        for (int seed = 0; seed < 64; seed++)
        {
            Point start = new(-20, 50), end = new(start.X + distance, start.Y);
            var path = PointerPath.Between(start, end, new Random(seed)).ToArray();
            if (distance >= 100)
                Assert.Contains(path, pixel => pixel.Y != start.Y);
            var previous = start;
            foreach (var pixel in path)
            {
                Assert.InRange(pixel.X, previous.X, end.X);
                Assert.InRange(Math.Abs(pixel.Y - start.Y), 0, (int)Math.Ceiling(Math.Min(36, distance * 0.1)));
                Assert.NotEqual(previous, pixel);
                previous = pixel;
            }
            Assert.Equal(end, previous);
        }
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
