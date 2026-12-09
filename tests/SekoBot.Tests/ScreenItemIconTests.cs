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
    public void A_glowing_axe_is_not_taken_for_a_bow()
    {
        // 2026-12-09: new items glow in the bag; a bow's thin picture fitted inside a glowing axe's slot, the axe was
        // taken for a bow. The axe has much the bow's picture hasn't: known as an axe.
        using var frame = ScreenWindowTests.Screen(("envanter-parlayan.png", 0, 0));
        string folder = Path.Combine(Path.GetTempPath(), $"ikon-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "resimler.json");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Ekran", "ikon-yay-balta.json"), path);
        try
        {
            var book = new VisionIconBook(path);
            Assert.Equal("Büyük Balta", book.Find(ScreenItemIcon.Prints(frame, 2, 5)));
            Assert.Equal("Büyük Balta", book.Find(ScreenItemIcon.Prints(frame, 5, 2)));
            // The bow, glowing too: still a bow.
            Assert.Equal("Yay", book.Find(ScreenItemIcon.Prints(frame, 6, 4)));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void An_item_taught_by_hand_is_known_at_once_and_a_wrong_name_replaced()
    {
        using var frame = ScreenWindowTests.Screen(("envanter-iksirler.png", 0, 0));
        string folder = Path.Combine(Path.GetTempPath(), $"ikon-{Guid.NewGuid():N}");
        string path = Path.Combine(folder, "resimler.json");
        try
        {
            var book = new VisionIconBook(path);
            using var picture = new System.Drawing.Bitmap(20, 20);
            // Taught once: known at once (no second read waited for), its picture kept.
            book.Teach("Demir Plaka Zırh+0", ScreenItemIcon.Prints(frame, 0, 1), picture);
            Assert.Equal("Demir Plaka Zırh", new VisionIconBook(path).Find(ScreenItemIcon.Prints(frame, 0, 2)));
            Assert.True(File.Exists(Path.Combine(folder, "gorunum-esya-gorselleri", VisionItems.Plain("Demir Plaka Zırh") + ".png")));
            // Taught again with the right name: the wrong one gone.
            book.Teach("Kırmızı İksir (B)", ScreenItemIcon.Prints(frame, 0, 1), picture);
            Assert.Equal("Kırmızı İksir (B)", book.Find(ScreenItemIcon.Prints(frame, 0, 2)));
            Assert.DoesNotContain(book.Learnt(), l => l.Name == "Demir Plaka Zırh" && l.Prints > 0);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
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
            // Read once, then PARDUS restarted (an update): the first read kept in its file, listed as waiting.
            book = new VisionIconBook(path);
            Assert.Contains(book.Learnt(), l => l.Name == "Kırmızı İksir (B)" && l.Waiting);
            // The same name with the same picture again (another slot): learnt.
            Assert.True(book.Learn("Kırmızı İksir (B)+0", ScreenItemIcon.Prints(frame, 0, 2)));
            Assert.DoesNotContain(book.Learnt(), l => l.Waiting && l.Name == "Kırmızı İksir (B)");
            Assert.Equal("Kırmızı İksir (B)", new VisionIconBook(path).Find(ScreenItemIcon.Prints(frame, 0, 1)));
            Assert.Null(book.Find(ScreenItemIcon.Prints(frame, 0, 4)));
        }
        finally
        {
            File.Delete(path);
            File.Delete(Path.ChangeExtension(path, null) + "-bekleyen.json");
        }
    }

    [Fact]
    public void A_learnt_item_is_listed_and_forgotten_when_wrong()
    {
        using var frame = ScreenWindowTests.Screen(("envanter-iksirler.png", 0, 0));
        string folder = Path.Combine(Path.GetTempPath(), $"ikon-{Guid.NewGuid():N}");
        string path = Path.Combine(folder, "resimler.json");
        try
        {
            var book = new VisionIconBook(path);
            Assert.Empty(book.Learnt());
            book.Learn("Kırmızı İksir (B)+0", ScreenItemIcon.Prints(frame, 0, 1));
            book.Learn("Kırmızı İksir (B)+0", ScreenItemIcon.Prints(frame, 0, 2));
            // A picture kept by an older version, its name only plain on the file.
            Directory.CreateDirectory(Path.Combine(folder, "gorunum-esya-gorselleri"));
            using (var picture = new System.Drawing.Bitmap(8, 8))
                picture.Save(Path.Combine(folder, "gorunum-esya-gorselleri", "azapyelpazesi.png"));
            var learnt = book.Learnt(plain => plain == "azapyelpazesi" ? "Azap Yelpazesi" : null);
            Assert.Equal(["Azap Yelpazesi", "Kırmızı İksir (B)"], learnt.Select(l => l.Name));
            Assert.Equal(0, learnt[0].Prints);
            Assert.True(learnt[1].Prints > 0);
            // The wrong ones forgotten: not known by the picture any more, nor listed (here nor in the file).
            Assert.True(book.Forget("Kırmızı İksir (B)"));
            Assert.True(book.Forget("Azap Yelpazesi+2"));
            Assert.Null(book.Find(ScreenItemIcon.Prints(frame, 0, 1)));
            Assert.Empty(book.Learnt());
            Assert.Empty(new VisionIconBook(path).Learnt());
            Assert.False(book.Forget("Kırmızı İksir (B)"));
        }
        finally
        {
            Directory.Delete(folder, true);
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

    [Fact]
    public void A_glowing_new_item_is_known_by_the_item_itself()
    {
        // Seen 2026-12-08: the game lights a fresh item's slot purple with sparkles; the whole picture then differs
        // from the kept one, the item itself hardly.
        using var frame = ScreenWindowTests.Screen(("envanter-parlak-esyalar.png", 0, 0));
        string path = Path.Combine(Path.GetTempPath(), $"ikon-{Guid.NewGuid():N}.json");
        try
        {
            var book = new VisionIconBook(path);
            // Learnt from the one not glowing (row 0, column 1), read twice.
            book.Learn("Kayısı Ağacı Çan+0", ScreenItemIcon.Prints(frame, 0, 1));
            Assert.True(book.Learn("Kayısı Ağacı Çan+0", ScreenItemIcon.Prints(frame, 0, 1)));
            // The two glowing ones: known.
            Assert.Equal("Kayısı Ağacı Çan", book.Find(ScreenItemIcon.Prints(frame, 0, 0)));
            Assert.Equal("Kayısı Ağacı Çan", book.Find(ScreenItemIcon.Prints(frame, 0, 3)));
            // Others not taken for it: a potion, a fan, a glowing spear.
            Assert.Null(book.Find(ScreenItemIcon.Prints(frame, 0, 2)));
            Assert.Null(book.Find(ScreenItemIcon.Prints(frame, 0, 4)));
            Assert.Null(book.Find(ScreenItemIcon.Prints(frame, 2, 3)));
        }
        finally
        {
            File.Delete(path);
            File.Delete(Path.ChangeExtension(path, null) + "-bekleyen.json");
        }
    }
}
