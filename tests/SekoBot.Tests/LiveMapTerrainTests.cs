using System.Drawing;
using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Memory;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The live map's layers in the memory mode: the ground, what stands on it, the whole map's mobs.</summary>
public class LiveMapTerrainTests
{
    [Fact]
    public void The_map_shows_hills_solids_learned_places_and_far_mobs()
    {
        const int n = 200;
        var h = new int[n * n];
        for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
                h[r * n + c] = 1000 + (c > 150 ? 2000 : c * 4);
        var terrain = new MapTerrain("t", [new MapBlock { Name = "wall", Points = [1000, 1000, 2000, 1000, 2000, 2000, 1000, 2000] }], DateTime.Now)
        {
            Slopes = new SlopeMap(new HeightGrid("t", 0, 0, 30, n, n, h)),
        };
        var world = new WorldSnapshot(new Vec3(3000, 3000, 0), null, [], 3, "t", null, null, false, 30);
        WorldMob[] far = [new(7, 101, "Kurt", 5, 10, 10, new Vec3(4000, 4000, 0)), new(8, 8001, "Metin", 5, 10, 10, new Vec3(500, 4500, 0), IsMetin: true)];
        var scene = LiveMap.WithMap(LiveMap.FromWorld(world, null, new BotProfile()), world, far, [(2500, 4500, 200)]);
        Assert.Equal(2, scene.Far.Count);
        Assert.Contains("haritada 1 mob, 1 metin", scene.Counts);

        Color At(BotProfile profile, double x, double y)
        {
            using var live = new LiveMap(() => (scene, ""), _ => null, () => profile) { Size = new Size(600, 600), TerrainOf = _ => terrain };
            live.ToggleWhole();
            using var bmp = new Bitmap(600, 600);
            live.DrawToBitmap(bmp, new Rectangle(0, 0, 600, 600));
            double scale = 576.0 / 6000;
            return bmp.GetPixel((int)(300 + (x - 3000) * scale), (int)(300 + (y - 3000) * scale));
        }
        var off = new BotProfile { MapSolids = false, MapRelief = false };
        Assert.NotEqual(At(off, 1700, 1700), At(new BotProfile(), 1700, 1700)); // the wall
        Assert.NotEqual(At(off, 4500, 3600), At(new BotProfile(), 4500, 3600)); // the steep side
    }
}
