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

    [Fact]
    public void A_line_is_kept_off_along_its_whole_length()
    {
        var line = new VisionObstacles.Spot { Shape = ObstacleShape.Line, X = 0, Y = 0, X2 = 3000, Y2 = 3000, Manual = true };
        var points = line.Fill(300);
        // No gap: every place on the line has a point within a step.
        for (double t = 0; t <= 1; t += 0.05)
        {
            double x = 3000 * t, y = 3000 * t;
            Assert.Contains(points, p => Math.Sqrt((p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y)) < 300);
        }
        // Far from it: nothing.
        Assert.DoesNotContain(points, p => p.X > 2000 && p.Y < 500);
    }

    [Fact]
    public void A_box_is_an_obstacle_inside_and_a_click_inside_takes_it_away()
    {
        var box = new VisionObstacles.Spot { Shape = ObstacleShape.Box, X = 1000, Y = 1000, X2 = 3000, Y2 = 2000, Manual = true };
        Assert.Equal(0, box.Distance(2000, 1500));
        Assert.Equal(500, box.Distance(3500, 1500), 3);
        var points = box.Fill(400);
        Assert.Contains(points, p => Math.Abs(p.X - 2000) < 400 && Math.Abs(p.Y - 1500) < 400);
        Assert.All(points, p => Assert.True(box.Distance(p.X, p.Y) <= 200));
        var spots = new List<VisionObstacles.Spot> { box };
        Assert.False(VisionObstacles.Toggle(spots, 2000, 1500, At));
        Assert.Empty(spots);
    }

    [Fact]
    public void An_obstacle_grows_and_shrinks_round_its_middle()
    {
        var circle = new VisionObstacles.Spot { X = 0, Y = 0, Manual = true };
        Assert.Equal(VisionObstacles.Reach, circle.Size);
        circle.Grow(2);
        Assert.Equal(VisionObstacles.Reach * 2, circle.Size);
        var box = new VisionObstacles.Spot { Shape = ObstacleShape.Box, X = 0, Y = 0, X2 = 1000, Y2 = 1000, Manual = true };
        box.Grow(2);
        Assert.Equal((-500.0, -500.0, 1500.0, 1500.0), (box.X, box.Y, box.X2, box.Y2));
        // Never smaller than a metre or two.
        for (int i = 0; i < 40; i++)
            box.Grow(0.5);
        Assert.True(Math.Abs(box.X2 - box.X) >= VisionObstacles.MinSize * 2 - 1);
    }

    [Fact]
    public void A_drag_draws_the_tools_shape()
    {
        var circle = SekoBot.UI.LiveMap.ShapeOf(ObstacleShape.Circle, (0, 0), (300, 400));
        Assert.Equal((ObstacleShape.Circle, 500.0), (circle.Shape, circle.Size));
        var line = SekoBot.UI.LiveMap.ShapeOf(ObstacleShape.Line, (0, 0), (300, 400));
        Assert.Equal((ObstacleShape.Line, 300.0, 400.0), (line.Shape, line.X2, line.Y2));
    }
}
