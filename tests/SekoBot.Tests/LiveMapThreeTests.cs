using System.Drawing;
using System.Windows.Forms;
using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Memory;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The live map in three dimensions: where points are seen, what hides what, and the map drawn with it.</summary>
public class LiveMapThreeTests
{
    private static readonly View3D Above = new(1000, 2000, 50, 0, 90, 5000, 400, 300);

    [Fact]
    public void Points_are_seen_where_they_are()
    {
        var (x, y, depth) = Above.Project(1000, 2000, 50);
        Assert.Equal((200, 150, 5000), (x, y, depth));
        Assert.True(Above.Project(1500, 2000, 50).X > 200); // east on the right
        Assert.True(Above.Project(1000, 1500, 50).Y < 150); // north (smaller Y) up
        var turned = Above with { Yaw = 90 };
        Assert.True(turned.Project(1500, 2000, 50).Y < 150); // looking east: east up
        var low = Above with { Pitch = 30 };
        Assert.True(low.Project(1000, 2000, 500).Y < 150); // higher is further up
        Assert.True(low.Project(1000, 1000, 50).Depth > low.Project(1000, 3000, 50).Depth);
        Assert.True(low.Project(1000, 9000, 50).Depth < View3D.Near); // behind the camera
    }

    [Fact]
    public void The_ground_follows_the_mouse()
    {
        foreach (var view in new[] { Above, Above with { Yaw = 70 }, Above with { Yaw = 200 } })
        {
            var (dx, dy) = view.Dragged(40, -25);
            var (x, y, _) = (view with { X = view.X - dx, Y = view.Y - dy }).Project(view.X, view.Y, view.Z);
            Assert.Equal(240, x, 0.5);
            Assert.Equal(125, y, 0.5);
        }
    }

    [Fact]
    public void A_wall_hides_what_is_behind_it()
    {
        var relief = new Relief3D();
        var view = new View3D(0, 0, 0, 0, 20, 3000, 320, 240);
        bool Seen(double x, double y) { var (px, py, d) = view.Project(x, y, 0); return relief.Seen(px, py, d); }
        relief.Draw(view, (_, _) => 0, null, []);
        Assert.True(Seen(0, -600) && Seen(0, 600));
        var ground = relief.Pixels[120 * 320 + 160];
        relief.Draw(view, (_, _) => 0, null, [new Prism([-400, -100, 400, -100, 400, 0, -400, 0], 0, 600, 0x808080)]);
        Assert.False(Seen(0, -600));
        Assert.True(Seen(0, 600));
        Assert.NotEqual(ground, relief.Pixels[110 * 320 + 160]);
    }

    private static (MapTerrain Terrain, MapScene Scene) World()
    {
        const int n = 200;
        var h = new int[n * n];
        for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
                h[r * n + c] = c < 3 ? -2000 : 1000 + (int)(500 * Math.Sin(r / 20.0) * Math.Cos(c / 25.0));
        var terrain = new MapTerrain("t", [new MapBlock { Name = "wall", Points = [2000, 2000, 3000, 2000, 3000, 2200, 2000, 2200], Bottom = 900, Top = 1600 },
            new MapBlock { Name = "tree_1", Points = [4000, 4000, 4400, 4000, 4400, 4400, 4000, 4400], Bottom = 900, Top = 1900, Passable = true }], DateTime.Now)
        {
            Slopes = new SlopeMap(new HeightGrid("t", 0, 0, 30, n, n, h)),
        };
        var world = new WorldSnapshot(new Vec3(3000, 3000, 0), null, [], 3, "t", null, null, false, 30);
        WorldMob[] far = [new(7, 101, "Kurt", 5, 10, 10, new Vec3(4000, 3500, 0)), new(8, 8001, "Metin", 5, 10, 10, new Vec3(2500, 3500, 0), IsMetin: true)];
        return (terrain, LiveMap.WithMap(LiveMap.FromWorld(world, [new Vec3(3500, 3500, 0)], new BotProfile()), world, far, [(2500, 4500, 200)]));
    }

    [Fact]
    public void Bodies_stand_on_the_ground_and_trees_get_a_crown()
    {
        var (terrain, _) = World();
        var bodies = LiveMap.Bodies(terrain.Blocks, terrain.Slopes!);
        Assert.Equal(4, bodies.Count);
        Assert.Equal(1600, bodies[0].Top);
        Assert.Equal(2, bodies.Count(b => b.Pointed));
        // The game's invisible walls are marked on the ground, not stood up.
        Assert.Empty(LiveMap.Bodies([new MapBlock { Name = "Cube12", Points = [0, 0, 900, 0, 900, 900], Top = 8000 }], terrain.Slopes!));
        Assert.Null(LiveMap.SmoothGround(terrain.Slopes!, -500, 50));
    }

    [Fact]
    public void The_map_turns_three_dimensional_and_back()
    {
        var (terrain, scene) = World();
        var profile = new BotProfile();
        using var live = new LiveMap(() => (scene, ""), _ => null, () => profile) { Size = new Size(500, 500), TerrainOf = _ => terrain };
        using var bmp = new Bitmap(500, 500);
        Color Middle() { live.DrawToBitmap(bmp, new Rectangle(0, 0, 500, 500)); return bmp.GetPixel(120, 330); }
        var flat = Middle();
        profile.MapThree = true;
        Assert.NotEqual(flat, Middle());
        live.ToggleWhole();
        Middle();
        profile.MapThree = false;
        live.ToggleWhole();
        Assert.Equal(flat, Middle());
    }
}
