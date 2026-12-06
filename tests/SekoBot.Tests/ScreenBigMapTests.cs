using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The game's M map: known on the screen, the character's arrow on it, the map told by its picture.</summary>
public class ScreenBigMapTests
{
    [Fact]
    public void The_open_M_map_its_picture_and_the_arrow_are_found()
    {
        var frame = ScreenWindowTests.Screen(("buyuk-harita.png", 1090, 140));
        var seen = ScreenBigMap.Find(frame);
        Assert.NotNull(seen);
        Assert.InRange(seen!.Picture.Left, 1109, 1113);
        Assert.InRange(seen.Picture.Top, 188, 192);
        Assert.InRange(seen.Picture.Width, 260, 266);
        Assert.InRange(seen.Close.X, 1368, 1378);
        var arrow = ScreenBigMap.Arrow(frame, seen.Picture);
        Assert.NotNull(arrow);
        Assert.InRange(arrow!.Value.X, 1188, 1194);
        Assert.InRange(arrow.Value.Y, 246, 252);
        // The picture is c2's, kept before.
        var kept = ScreenBigMap.ShapeOfFile(Path.Combine(AppContext.BaseDirectory, "Ekran", "c2-yollar.png"));
        Assert.NotNull(kept);
        Assert.True(ScreenBigMap.Alikeness(ScreenBigMap.Shape(frame, seen.Picture), kept!) > ScreenBigMap.SameMap);
    }

    [Fact]
    public void Other_screens_are_not_the_M_map()
    {
        Assert.Null(ScreenBigMap.Find(ScreenWindowTests.Screen(("satici-dukkan.png", 390, 110))));
        Assert.Null(ScreenBigMap.Find(ScreenWindowTests.Screen(("satici-kasaba.png", 600, 340))));
    }
}
