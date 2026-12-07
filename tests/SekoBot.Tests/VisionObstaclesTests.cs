using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

/// <summary>GÖRÜNTÜ mode's obstacles (<see cref="VisionObstacles"/>): only the user's, put and taken away on the live map.</summary>
public class VisionObstaclesTests
{
    private static readonly DateTime At = new(2026, 12, 7, 12, 0, 0);

    [Fact]
    public void A_click_puts_an_obstacle_and_a_click_on_it_takes_it_away()
    {
        var spots = new List<VisionObstacles.Spot>();
        Assert.True(VisionObstacles.Toggle(spots, 1000, 1000, At));
        var spot = Assert.Single(spots);
        Assert.True(spot.Sure);
        // Another far off: a second one.
        Assert.True(VisionObstacles.Toggle(spots, 5000, 1000, At));
        Assert.Equal(2, spots.Count);
        // A click near the first (within its reach): it goes.
        Assert.False(VisionObstacles.Toggle(spots, 1200, 1100, At));
        Assert.DoesNotContain(spots, s => s.X == 1000);
        Assert.Single(spots);
    }

    [Fact]
    public void The_bots_own_catches_of_before_are_not_obstacles()
    {
        var old = new VisionObstacles.Spot { X = 1000, Y = 1000, Hits = 4, Leafy = true };
        Assert.False(old.Sure);
        // A click on it puts the user's own there (the old one isn't taken for it).
        var spots = new List<VisionObstacles.Spot> { old };
        Assert.True(VisionObstacles.Toggle(spots, 1000, 1000, At));
        Assert.Equal(2, spots.Count);
    }
}
