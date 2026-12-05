using System.Drawing.Imaging;
using SekoBot.Capture;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The death window from the picture: a piece of a real game screen laid where it was.</summary>
public class ScreenDeathTests
{
    private static Frame Screen(params (string File, int X, int Y)[] pieces)
    {
        const int W = 1558, H = 1000;
        using var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(120, 40, 30));
            foreach (var (file, x, y) in pieces)
            {
                using var piece = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Ekran", file));
                g.DrawImageUnscaled(piece, x, y);
            }
        }
        var data = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var bytes = new byte[W * H * 4];
        System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        bmp.UnlockBits(data);
        return Frame.FromArray(W, H, bytes);
    }

    [Fact]
    public void The_death_window_with_its_button_ready()
    {
        using var frame = Screen(("olum-pencere.png", 640, 100));
        Assert.Equal(DeathWindow.Ready, ScreenDeath.Read(frame));
    }

    [Fact]
    public void The_death_window_its_button_not_clickable_yet()
    {
        using var frame = Screen(("olum-pencere-bekle.png", 640, 100));
        Assert.Equal(DeathWindow.Waiting, ScreenDeath.Read(frame));
    }

    [Fact]
    public void No_death_window_on_a_red_screen_or_an_ordinary_one()
    {
        using var red = Screen();
        Assert.Equal(DeathWindow.None, ScreenDeath.Read(red));
        // An item's name (white on a dark box) at that height: not the window.
        using var item = Screen(("esya-elbise.png", 700, 120));
        Assert.Equal(DeathWindow.None, ScreenDeath.Read(item));
    }
}
