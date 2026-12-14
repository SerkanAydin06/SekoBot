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
