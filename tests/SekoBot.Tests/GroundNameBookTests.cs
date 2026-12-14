using System.Drawing.Imaging;
using SekoBot.Capture;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The names on the ground known again by their picture (pieces of real game screens, the ground behind them
/// different each time).</summary>
public class GroundNameBookTests
{
    private static (Frame Frame, Rectangle Label) Piece(string file)
    {
        using var bmp = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Ekran", file));
        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var bytes = new byte[bmp.Width * bmp.Height * 4];
        for (int y = 0; y < bmp.Height; y++)
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, bytes, y * bmp.Width * 4, bmp.Width * 4);
        bmp.UnlockBits(data);
        // Cut with 8 px round the name's box.
        return (Frame.FromArray(bmp.Width, bmp.Height, bytes), new Rectangle(8, 8, bmp.Width - 16, bmp.Height - 16));
    }

    private static GroundPrint Print(string file)
    {
        var (frame, label) = Piece(file);
        using (frame)
            return GroundPrint.Of(frame, label) ?? throw new InvalidOperationException(file);
    }

    [Fact]
    public void The_same_name_over_another_ground_is_the_same_picture_another_name_is_not()
    {
        var yang1 = Print("yer-adi-yang-1.png");
        var yang2 = Print("yer-adi-yang-2.png");
        var amija1 = Print("yer-adi-amija-1.png");
        var amija2 = Print("yer-adi-amija-2.png");
        Assert.NotNull(GroundNameBook.Alike(yang1, yang2));
        // The text reader read this one "Amip+0" (no item): its picture is the other one's.
        Assert.NotNull(GroundNameBook.Alike(amija1, amija2));
        Assert.Null(GroundNameBook.Alike(yang1, amija1));
        Assert.Null(GroundNameBook.Alike(amija2, yang2));
    }

    [Fact]
    public void A_picture_is_trusted_once_read_so_twice_some_time_apart()
    {
        var book = new GroundNameBook(null);
        var t = new DateTime(2026, 12, 14, 22, 0, 0);
        book.Learn(1000, Print("yer-adi-amija-2.png"), "Amija+0", t);
        Assert.Null(book.Know(1000, Print("yer-adi-amija-1.png")));
        // Read again a moment later (the same label): not counted.
        book.Learn(1000, Print("yer-adi-amija-2.png"), "Amija+0", t.AddSeconds(5));
        Assert.Null(book.Know(1000, Print("yer-adi-amija-1.png")));
        book.Learn(1000, Print("yer-adi-amija-2.png"), "Amija+0", t.AddSeconds(40));
        Assert.Equal("Amija+0", book.Know(1000, Print("yer-adi-amija-1.png")));
        // Another screen height: not this one's pictures; another name: not known.
        Assert.Null(book.Know(720, Print("yer-adi-amija-1.png")));
        Assert.Null(book.Know(1000, Print("yer-adi-yang-1.png")));
    }

    [Fact]
    public void A_picture_read_to_two_names_is_not_known()
    {
        var book = new GroundNameBook(null);
        var t = new DateTime(2026, 12, 14, 22, 0, 0);
        foreach (string name in new[] { "Yang", "Yang+0" })
        {
            book.Learn(1000, Print("yer-adi-yang-1.png"), name, t);
            book.Learn(1000, Print("yer-adi-yang-1.png"), name, t.AddMinutes(1));
        }
        Assert.Null(book.Know(1000, Print("yer-adi-yang-2.png")));
    }

    /// <summary>A print with some of its pixels hidden (something over it), cut to what is left as the screen's would be.</summary>
    private static GroundPrint Hide(GroundPrint p, Func<int, int, bool> hidden)
    {
        int left = p.Width, right = -1, top = p.Height, bottom = -1;
        for (int y = 0; y < p.Height; y++)
            for (int x = 0; x < p.Width; x++)
                if (p.On[y * p.Width + x] && !hidden(x, y))
                    (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
        int w = right - left + 1, h = bottom - top + 1;
        var on = new bool[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                on[y * w + x] = p.On[(y + top) * p.Width + x + left] && !hidden(x + left, y + top);
        return new GroundPrint(w, h, on);
    }

    private static GroundNameBook Trusted(params (string File, string Name)[] known)
    {
        var book = new GroundNameBook(null);
        var t = new DateTime(2026, 12, 14, 22, 0, 0);
        foreach (var (file, name) in known)
        {
            book.Learn(1000, Print(file), name, t);
            book.Learn(1000, Print(file), name, t.AddMinutes(1));
        }
        return book;
    }

    [Fact]
    public void A_name_with_its_lower_or_upper_part_hidden_is_known_by_the_rest()
    {
        // The user (2026-12-14): an owner's green name over the lower half of a name: never read before.
        var book = Trusted(("yer-adi-amija-2.png", "Amija+0"), ("yer-adi-yang-1.png", "Yang"));
        var amija = Print("yer-adi-amija-1.png");
        var lower = Hide(amija, (x, y) => y >= amija.Height * 0.65);
        Assert.Null(book.Know(1000, lower));
        Assert.Equal("Amija+0", book.KnowCovered(1000, lower));
        var yang = Print("yer-adi-yang-2.png");
        Assert.Equal("Yang", book.KnowCovered(1000, Hide(yang, (x, y) => y < yang.Height * 0.3)));
        // Something over it that adds writing of its own: not a part of it.
        var added = Hide(amija, (x, y) => y >= amija.Height * 0.65);
        var more = (bool[])added.On.Clone();
        for (int y = 0; y < added.Height; y += 2)
            more[y * added.Width + added.Width / 2] = more[y * added.Width + added.Width / 2 + 1] = true;
        Assert.Null(book.KnowCovered(1000, new GroundPrint(added.Width, added.Height, more)));
    }

    [Fact]
    public void A_name_with_an_end_hidden_is_not_taken_for_the_longer_name()
    {
        // "Abanoz" of "Abanoz Küpe+0", "+0" not seen: the end may be another name's or another upgrade.
        var book = Trusted(("yer-adi-amija-2.png", "Amija+0"));
        var amija = Print("yer-adi-amija-1.png");
        Assert.Null(book.KnowCovered(1000, Hide(amija, (x, y) => x >= amija.Width - 8)));
        Assert.Null(book.KnowCovered(1000, Hide(amija, (x, y) => x < 8)));
        // The whole name is no "part" of itself.
        Assert.Null(book.KnowCovered(1000, amija));
        Assert.Equal("Amija+0", book.Know(1000, amija));
    }

    [Fact]
    public void The_book_is_kept_in_its_file()
    {
        string path = Path.Combine(Path.GetTempPath(), $"yer-adlari-{Guid.NewGuid():N}.json");
        try
        {
            var book = new GroundNameBook(path);
            var t = DateTime.Now;
            book.Learn(1000, Print("yer-adi-yang-1.png"), "Yang", t.AddMinutes(-2));
            book.Learn(1000, Print("yer-adi-yang-1.png"), "Yang", t);
            book.SaveNow(force: true);
            var again = new GroundNameBook(path);
            Assert.Equal("Yang", again.Know(1000, Print("yer-adi-yang-2.png")));
            Assert.Equal(1, again.Count(1000));
            var print = Print("yer-adi-yang-1.png");
            var back = GroundPrint.FromBits(print.Width, print.Height, print.Bits());
            Assert.NotNull(back);
            Assert.Equal(print.On, back.On);
        }
        finally
        {
            foreach (string f in new[] { path, path + ".lock" })
                if (File.Exists(f))
                    File.Delete(f);
        }
    }
}
