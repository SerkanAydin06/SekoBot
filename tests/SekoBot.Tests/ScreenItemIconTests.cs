using SekoBot.Bot;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The items known by their picture: the same item alike in any slot, another not; learnt once, known after.</summary>
public class ScreenItemIconTests
{
    [Fact]
    public void The_same_item_is_alike_in_any_slot_and_another_is_not()
    {
        using var frame = ScreenWindowTests.Screen(("envanter-iksirler.png", 0, 0));
        // Red potions of 200, 200 and 176 (the count left out); a blue one.
        var red1 = ScreenItemIcon.Print(frame, 0, 1);
        Assert.InRange(ScreenItemIcon.Apart(red1, ScreenItemIcon.Print(frame, 0, 2)), 0, ScreenItemIcon.Alike);
        Assert.InRange(ScreenItemIcon.Apart(red1, ScreenItemIcon.Print(frame, 0, 3)), 0, ScreenItemIcon.Alike);
        Assert.True(ScreenItemIcon.Apart(red1, ScreenItemIcon.Print(frame, 0, 4)) > ScreenItemIcon.Alike * 2);
    }

    [Fact]
    public void An_item_learnt_is_known_by_its_picture()
    {
        using var frame = ScreenWindowTests.Screen(("envanter-iksirler.png", 0, 0));
        string path = Path.Combine(Path.GetTempPath(), $"ikon-{Guid.NewGuid():N}.json");
        try
        {
            var book = new VisionIconBook(path);
            Assert.Null(book.Find(ScreenItemIcon.Print(frame, 0, 2)));
            Assert.True(book.Learn("Kırmızı İksir (B)+0", ScreenItemIcon.Print(frame, 0, 1)));
            Assert.Equal("Kırmızı İksir (B)", new VisionIconBook(path).Find(ScreenItemIcon.Print(frame, 0, 2)));
            Assert.Null(book.Find(ScreenItemIcon.Print(frame, 0, 4)));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
