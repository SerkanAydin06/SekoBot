using System.Drawing.Imaging;
using SekoBot.Capture;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The numbers over the HP bar and the close button of a window the game opens, from real screen pieces.</summary>
public class ScreenNumbersTests
{
    private const int W = 1558, H = 1000;

    private static Frame Screen(string file, int x, int y)
    {
        using var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(40, 70, 30));
            using var piece = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Ekran", file));
            g.DrawImageUnscaled(piece, x, y);
        }
        var data = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var bytes = new byte[W * H * 4];
        System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        bmp.UnlockBits(data);
        return Frame.FromArray(W, H, bytes);
    }

    [Theory]
    [InlineData("can-sayi.png", 537, 876)]
    [InlineData("can-sayi-118.png", 118, 836)]
    [InlineData("can-sayi-parilti.png", 592, 1196)]
    [InlineData("can-dirilince.png", 2, 1196)] // back up after "Burada yeniden başla"
    [InlineData("can-happy-hour.png", 621, 1196, 0, 850)] // the event's red banner right over the bars
    [InlineData("can-kalkinca.png", 358, 1196, 0, 850)] // back up, the banner over it and MP found a few rows short // a glint over the bar where its full part ends
    public void The_hp_numbers_are_read(string file, int now, int most, int x = 40, int y = 950)
    {
        using var frame = Screen(file, x, y);
        var bars = ScreenBars.Read(frame);
        Assert.NotNull(bars.HpArea);
        Assert.Equal((now, most), ScreenNumbers.Read(frame, bars.HpArea!.Value));
        Assert.Equal((double)now / most, bars.Hp!.Value, 3);
    }

    [Fact]
    public void A_window_s_close_button_is_found()
    {
        using var frame = Screen("pencere-kapat.png", 940, 190);
        var found = ScreenPopup.Find(frame);
        Assert.NotNull(found);
        Assert.InRange(found!.Value.Close.X, 980, 996);
        Assert.InRange(found.Value.Close.Y, 218, 232);
        using var plain = Screen("can-sayi.png", 40, 950);
        Assert.Null(ScreenPopup.Find(plain));
    }

    [Fact]
    public void The_big_event_windows_gold_close_button_is_found()
    {
        // 2026-12-15 03:22, after logging in again: the window over the whole play, its X gold on dark blue.
        using var frame = Screen("etkinlik-penceresi.png", 820, 0);
        var found = ScreenPopup.Find(frame);
        Assert.NotNull(found);
        Assert.InRange(found!.Value.Close.X, 1190, 1215);
        Assert.InRange(found.Value.Close.Y, 44, 68);
    }
}
