using SekoBot.Bot;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The items known by their picture: the same item alike in any slot, another not; learnt when read twice so, known after.</summary>
public class ScreenItemIconTests
{
    [Fact]
    public void The_same_item_is_alike_in_any_slot_and_another_is_not()
    {
        using var frame = ScreenWindowTests.Screen(("envanter-iksirler.png", 0, 0));
        // Red potions of 200, 200 and 176 (the count left out); a blue one.
        var red1 = ScreenItemIcon.Print(frame, 0, 1);
        Assert.InRange(ScreenItemIcon.Apart(red1, ScreenItemIcon.Print(frame, 0, 2)), 0, ScreenItemIcon.Alike);
        // 176 (its count's digits reach into the picture a little): far nearer than another item, whatever empty slot
        // the other tests saw last (the empty slot's picture is shared).
        double blue = ScreenItemIcon.Apart(red1, ScreenItemIcon.Print(frame, 0, 4));
        Assert.True(ScreenItemIcon.Apart(red1, ScreenItemIcon.Print(frame, 0, 3)) < blue / 3);
        Assert.True(blue > ScreenItemIcon.Alike * 2);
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
            // Read once: not learnt yet (a name read with another item's picture once must not stick).
            Assert.False(book.Learn("Kırmızı İksir (B)+0", ScreenItemIcon.Prints(frame, 0, 1)));
            Assert.Null(book.Find(ScreenItemIcon.Print(frame, 0, 2)));
            // Another name with the blue one once only: not learnt.
            Assert.False(book.Learn("Demir Plaka Zırh+0", ScreenItemIcon.Prints(frame, 0, 4)));
            // The same name with the same picture again (another slot): learnt.
            Assert.True(book.Learn("Kırmızı İksir (B)+0", ScreenItemIcon.Prints(frame, 0, 2)));
            Assert.Equal("Kırmızı İksir (B)", new VisionIconBook(path).Find(ScreenItemIcon.Prints(frame, 0, 1)));
            Assert.Null(book.Find(ScreenItemIcon.Prints(frame, 0, 4)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_picked_items_picture_gets_its_own_upgrade_written()
    {
        Assert.Equal("+1", SekoBot.Bot.BotEngine.Plus("Azap Yelpazesi+1"));
        Assert.Equal("+12", SekoBot.Bot.BotEngine.Plus("Hilal Kılıç+12"));
        Assert.Equal("", SekoBot.Bot.BotEngine.Plus("Kaplan Postu"));
        using var picture = new System.Drawing.Bitmap(60, 120);
        using var relabelled = SekoBot.Bot.BotEngine.Relabel(picture, "+7");
        Assert.Equal(picture.Size, relabelled.Size);
    }
}
