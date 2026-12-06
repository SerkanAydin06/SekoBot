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
        Assert.Equal(new Rectangle(1111, 190, 263, 352), seen!.Picture);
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
    public void The_picture_is_put_right_by_its_edges_when_the_title_is_taken_a_little_off()
    {
        // Seen live: the window a pixel up and left, its title taken 8 px off: the map not known.
        var frame = ScreenWindowTests.Screen(("buyuk-harita-2.png", 0, 0));
        var seen = ScreenBigMap.Find(frame);
        Assert.NotNull(seen);
        Assert.Equal(new Rectangle(1110, 189, 263, 352), seen!.Picture);
        var kept = ScreenBigMap.ShapeOfFile(Path.Combine(AppContext.BaseDirectory, "Ekran", "c2-yollar.png"));
        Assert.True(ScreenBigMap.Alikeness(ScreenBigMap.Shape(frame, seen.Picture), kept!) > 0.95);
    }

    [Fact]
    public void Other_screens_are_not_the_M_map()
    {
        Assert.Null(ScreenBigMap.Find(ScreenWindowTests.Screen(("satici-dukkan.png", 390, 110))));
        Assert.Null(ScreenBigMap.Find(ScreenWindowTests.Screen(("satici-kasaba.png", 600, 340))));
    }
}
