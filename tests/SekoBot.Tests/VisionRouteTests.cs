using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

public class VisionRouteTests
{
    private static VisionRoutes.Route Route(params (double X, double Y)[] points) =>
        new() { Name = "Deneme", Points = [.. points.Select(p => new[] { p.X, p.Y })] };

    private static double Far((double X, double Y) a, (double X, double Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    [Fact]
    public void A_taught_route_is_walked_from_near_the_character_to_the_goal_either_way()
    {
        var route = Route((0, 0), (10000, 0), (10000, 10000));
        var there = VisionRoutes.WayAlong([route], (300, 400), (10000, 9800), 2500);
        Assert.NotNull(there);
        Assert.Equal((10000, 9800), there.Value.Corners[^1]);
        Assert.Contains(there.Value.Corners, c => Far(c, (10000, 0)) < 200);
        // Back the other way: the corner at (10000, 0) again, the end at the start.
        var back = VisionRoutes.WayAlong([route], (10100, 9900), (0, 300), 2500);
        Assert.NotNull(back);
        Assert.Equal((0, 300), back.Value.Corners[^1]);
        Assert.Contains(back.Value.Corners, c => Far(c, (10000, 0)) < 200);
    }

    [Fact]
    public void A_route_far_from_the_character_or_the_goal_is_not_used()
    {
        var route = Route((0, 0), (10000, 0));
        Assert.NotNull(VisionRoutes.WayAlong([route], (0, 6000), (10000, 0), 2500));
        Assert.Null(VisionRoutes.WayAlong([route], (0, 16000), (10000, 0), 2500));
        Assert.Null(VisionRoutes.WayAlong([route], (0, 0), (10000, 5000), 2500));
    }

    [Fact]
    public void A_walked_line_is_kept_by_its_corners()
    {
        var walked = Enumerable.Range(0, 50).Select(i => (i * 100.0, i % 2 * 20.0)).Concat(Enumerable.Range(1, 30).Select(i => (4900.0, i * 100.0))).ToList();
        var thin = VisionRoutes.Thin(walked, 80);
        Assert.InRange(thin.Count, 3, 4);
        Assert.Equal(walked[0], thin[0]);
        Assert.Equal(walked[^1], thin[^1]);
    }

    private static VisionHeat Heat()
    {
        var heat = new VisionHeat(Path.Combine(Path.GetTempPath(), "pardus-heat-" + Guid.NewGuid().ToString("N") + ".json"));
        // A trail east along y = 100, then north along x = 6100 (a gap of one cell at x 3000), walked many times.
        for (double x = 100; x <= 6100; x += 200)
            if (Math.Abs(x - 3100) > 1)
                heat.Add("c2", x, 100, true, 1);
        for (double y = 300; y <= 6100; y += 200)
            heat.Add("c2", 6100, y, true, 1);
        return heat;
    }

    [Fact]
    public void The_heat_map_trail_is_followed_across_a_small_gap()
    {
        var way = Heat().Route("c2", (0, 0), (6100, 6200), 2500);
        Assert.NotNull(way);
        Assert.Equal((6100, 6200), way[^1]);
        // Along the trail: the turn at its corner, not straight across the unwalked middle.
        Assert.Contains(way, c => Far(c, (6100, 100)) < 400);
    }

    [Fact]
    public void No_heat_map_trail_near_the_goal_no_way()
    {
        Assert.Null(Heat().Route("c2", (0, 0), (20000, 20000), 2500));
        Assert.Null(Heat().Route("c3", (0, 0), (6100, 6200), 2500));
    }

    [Fact]
    public void A_cell_caught_in_is_gone_round()
    {
        var heat = Heat();
        // Two ways round a block: the short one caught in many times.
        for (double x = 100; x <= 6100; x += 200)
            heat.Add("c2", x, 6100, true, 1);
        for (double y = 300; y <= 6100; y += 200)
            heat.Add("c2", 100, y, true, 1);
        for (int k = 0; k < 5; k++)
            heat.Stuck("c2", 6100, 3100);
        var way = heat.Route("c2", (0, 0), (6100, 6200), 2500);
        Assert.NotNull(way);
        Assert.Contains(way, c => Far(c, (100, 6100)) < 400);
    }

    [Fact]
    public void The_heat_map_cleared_is_empty()
    {
        var heat = Heat();
        Assert.NotEmpty(heat.Cells("c2"));
        heat.Clear();
        Assert.Empty(heat.Cells("c2"));
    }
}
