using System.Drawing;
using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The live map drawn from a screen-only scene (GÖRÜNTÜ: no memory), with and without the map known.</summary>
public class ScreenMapTests
{
    private static MapScene Scene(string map, double? yaw) => new(map, "Küçük haritadan  ·  görüntüden", "", 500, -300, yaw,
        [new(900, -100, Target: true), new(-400, 200)], [(100, 100)], [], [(900, -100)], (0, 0, 30), [(-1500, 800, 6)],
        "ekranda 2 mob  ·  1 eşya", Screen: true);

    [Theory]
    [InlineData("", null)]
    [InlineData("", -45.0)]
    [InlineData("c2", 120.0)] // a map with no roads kept here: drawn without its ground
    public void A_screen_scene_is_drawn(string map, double? yaw)
    {
        var scene = Scene(map, yaw);
        using var live = new LiveMap(() => (scene, ""), _ => null, () => new BotProfile()) { Size = new Size(420, 600), ShowCenterButton = true };
        using var bmp = new Bitmap(420, 600);
        live.DrawToBitmap(bmp, new Rectangle(0, 0, 420, 600));
        Assert.Equal("ekranda 2 mob  ·  1 eşya", live.Counts);
    }

    [Fact]
    public void No_scene_shows_why()
    {
        using var live = new LiveMap(() => (null, "Küçük harita okunuyor…"), _ => null, () => new BotProfile()) { Size = new Size(300, 300) };
        using var bmp = new Bitmap(300, 300);
        live.DrawToBitmap(bmp, new Rectangle(0, 0, 300, 300));
        Assert.Equal("", live.Counts);
    }
}
