using System.Collections;
using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

/// <summary>GÖRÜNTÜ mode's trip way (<see cref="RoadMap.TripWay"/>): by the roads, never straight through the fields.</summary>
public class TripWayTests
{
    /// <summary>A 300 × 300 m map with one road 5 m wide running east (rows 145–149).</summary>
    private static RoadMap EastRoad()
    {
        int n = 300;
        var road = new BitArray(n * n);
        for (int r = 145; r <= 149; r++)
            for (int c = 0; c < n; c++)
                road[r * n + c] = true;
        return new RoadMap("t", 0, 0, n, n, road);
    }

    /// <summary>How much of a way, walked in half-metre steps, is on the road.</summary>
    private static double OnRoadShare(RoadMap roads, (double X, double Y) from, List<(double X, double Y)> corners)
    {
        int all = 0, on = 0;
        var was = from;
        foreach (var c in corners)
        {
            int steps = (int)(Math.Sqrt(Math.Pow(c.X - was.X, 2) + Math.Pow(c.Y - was.Y, 2)) / 50) + 1;
            for (int i = 0; i < steps; i++)
            {
                double t = (double)i / steps;
                all++;
                if (roads.OnRoad(was.X + (c.X - was.X) * t, was.Y + (c.Y - was.Y) * t))
                    on++;
            }
            was = c;
        }
        return (double)on / all;
    }

    [Fact]
    public void A_farm_area_far_from_the_road_goes_to_the_road_first()
    {
        // 100 m north of the road (further than the 80 m the old way looked for one), the seller 250 m east, by the road.
        var roads = EastRoad();
        var from = (2000.0, 4700.0);
        var to = (27000.0, 14000.0);
        var way = roads.TripWay(from, to)!;
        Assert.NotNull(way);
        Assert.Equal(to, way.Corners[^1]);
        // The first corner is on the road, straight south (not a diagonal through the fields towards the seller).
        var first = way.Corners[0];
        Assert.True(roads.OnRoad(first.X, first.Y), $"first corner {first}");
        Assert.True(Math.Abs(first.X - from.Item1) < 1500, $"first corner {first}");
        Assert.True(way.RoadShare > 0.6, $"on the road {way.RoadShare:0.00}");
        Assert.InRange(OnRoadShare(roads, from, way.Corners), way.RoadShare - 0.01, way.RoadShare + 0.01);
    }

    [Fact]
    public void Both_ends_off_the_road_still_walk_along_it()
    {
        // Both 100 m north of the road, 250 m apart: straight is shorter, but through the trees: the road is taken.
        var roads = EastRoad();
        var way = roads.TripWay((2000, 4700), (27000, 4700))!;
        Assert.True(way.RoadShare > 0.4, $"on the road {way.RoadShare:0.00}");
        Assert.Contains(way.Corners, c => roads.OnRoad(c.X, c.Y));
    }

    [Fact]
    public void The_road_is_walked_even_when_the_way_by_it_is_longer()
    {
        // 125 m north of the road, the goal 200 m east: straight is far shorter, the road is still taken (off it the
        // ground is rough).
        var roads = EastRoad();
        var way = roads.TripWay((5000, 2000), (25000, 2000))!;
        Assert.Contains(way.Corners, c => roads.OnRoad(c.X, c.Y));
        Assert.True(way.RoadShare > 0.3, $"on the road {way.RoadShare:0.00}");
    }

    [Fact]
    public void A_goal_near_with_the_road_far_is_walked_to_directly()
    {
        var roads = EastRoad();
        var way = roads.TripWay((2000, 4700), (4000, 4700))!;
        Assert.Equal(0, way.RoadShare, 2);
        Assert.Single(way.Corners);
    }

    [Fact]
    public void No_road_at_all_still_gives_a_way_across()
    {
        var roads = new RoadMap("t", 0, 0, 100, 100, new BitArray(100 * 100));
        var way = roads.TripWay((500, 500), (9000, 9000))!;
        Assert.Equal((9000.0, 9000.0), way.Corners[^1]);
        Assert.Equal(0, way.RoadShare);
    }

    [Fact]
    public void The_way_to_the_road_goes_round_a_caught_spot()
    {
        var roads = EastRoad();
        var from = (5000.0, 7000.0);
        // Caught 40 m south, right between the bot and the road.
        var caught = new List<(double X, double Y, double R)> { (5000, 11000, 1200) };
        var way = roads.TripWay(from, (27000, 14700), caught)!;
        var was = from;
        foreach (var c in way.Corners)
        {
            for (int i = 0; i <= 40; i++)
            {
                double t = i / 40.0, x = was.Item1 + (c.X - was.Item1) * t, y = was.Item2 + (c.Y - was.Item2) * t;
                Assert.True(Math.Sqrt(Math.Pow(x - 5000, 2) + Math.Pow(y - 11000, 2)) >= 1100, $"through the caught spot at ({x:0}, {y:0})");
            }
            was = c;
        }
    }

    [Fact]
    public void Outside_the_map_gives_no_way()
    {
        Assert.Null(EastRoad().TripWay((-5000, 100), (2000, 2000)));
    }
}
