using SekoBot.Bot;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

/// <summary>Ways chosen by what is known of the ground: walked before, steep, full of mobs.</summary>
public class GroundKnowledgeTests
{
    private static MapTerrain Flat(Func<WalkedGround?>? trodden = null) => new("t", [], DateTime.Now) { Trodden = trodden };

    [Fact]
    public void The_walked_cells_are_known()
    {
        var ground = new WalkedGround([(0, 0), (5, -3)]);
        Assert.True(ground.Has(10, 10));
        Assert.True(ground.Has(5.5 * WalkedPaths.Cell, -2.5 * WalkedPaths.Cell));
        Assert.False(ground.Has(3 * WalkedPaths.Cell, 0));
        Assert.Equal(2, ground.Middles().Count());
        Assert.False(new WalkedGround([]).Has(0, 0));
    }

    [Fact]
    public void A_crowd_makes_the_ground_dearer_an_even_spread_does_not()
    {
        var even = new List<(double, double)>();
        for (int x = 0; x < 20; x++)
            for (int y = 0; y < 20; y++)
                even.Add((x * 1000 + 500, y * 1000 + 500));
        Assert.InRange(new CrowdMap(even).Cost(10500, 10500), 1f, 1.15f);
        var crowd = new CrowdMap([.. even, .. Enumerable.Repeat((10500.0, 10500.0), 60)]);
        Assert.Equal(CrowdMap.Most, crowd.Cost(10500, 10500));
        Assert.InRange(crowd.Cost(1500, 1500), 1f, 1.15f);
        Assert.Equal(1f, new CrowdMap([(0, 0)]).Cost(0, 0)); // too few to say anything
    }

    [Fact]
    public void A_way_goes_round_a_crowd()
    {
        Vec3 from = new(0, 0, 0), to = new(8000, 0, 0);
        var spread = new List<(double, double)>();
        for (int x = -5; x < 15; x++)
            for (int y = -10; y < 10; y++)
                spread.Add((x * 1000 + 500, y * 1000 + 500));
        var crowd = new CrowdMap([.. spread, .. Enumerable.Repeat((4000.0, 0.0), 80)]);
        Assert.Single(Flat().WayTo(from, to)!);
        var round = Flat().WayTo(from, to, crowd: crowd)!;
        Assert.Contains(round, p => Math.Abs(p.Y) > 1000);
        Assert.Equal(to.X, round[^1].X, 1.0);
    }

    [Fact]
    public void Ground_walked_before_is_taken_rather_than_unknown_ground_about_as_long()
    {
        // A lane walked 6 m beside the straight line.
        var cells = new List<(int, int)>();
        for (int x = -1; x <= 40; x++)
            for (int y = 2; y <= 3; y++)
                cells.Add((x, y));
        var ground = new WalkedGround(cells);
        Vec3 from = new(0, 0, 0), to = new(7600, 0, 0);
        // A rock on the straight line: round it on the walked side, whichever is a little shorter.
        var rock = new MapBlock { Name = "rock", Points = [3600, -300, 4000, -300, 4000, 380, 3600, 380], Bottom = -100, Top = 500 };
        var unknown = new MapTerrain("t", [rock], DateTime.Now).WayTo(from, to)!;
        Assert.Contains(unknown, p => p.Y < -300);
        var known = new MapTerrain("t", [rock], DateTime.Now) { Trodden = () => ground }.WayTo(from, to)!;
        Assert.Contains(known, p => p.Y > 380);
        Assert.DoesNotContain(known, p => p.Y < -300);
    }

    [Fact]
    public void The_rise_of_the_ground_is_measured()
    {
        const int n = 50;
        var h = new int[n * n];
        for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
                h[r * n + c] = c * 15; // half a unit up per unit
        var s = new SlopeMap(new HeightGrid("t", 0, 0, 30, n, n, h), 0);
        Assert.Equal(0.5, s.Rise(700, 700), 0.01);
        Assert.Equal(0, s.Rise(-500, -500));
    }
}
