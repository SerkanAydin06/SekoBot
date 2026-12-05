using System.Drawing.Imaging;
using SekoBot.Capture;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>Mobs found on screen by their names: pieces of a real game screen laid on a plain field where they sat.</summary>
public class ScreenMobsTests
{
    private static Frame Screen(params (string File, int X, int Y)[] pieces)
    {
        const int W = 1558, H = 1000;
        using var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(70, 95, 40));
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
    public void Each_mob_is_found_by_its_level_and_red_name_even_where_names_lie_over_each_other()
    {
        // Three wild dogs and three alpha wolves (two names over each other), two blue wolves (over each other).
        using var frame = Screen(("mob-1.png", 270, 505), ("mob-2.png", 690, 250));
        var mobs = ScreenMobs.Find(frame);
        Assert.Equal(8, mobs.Count);
        // The body under each name: in the piece it was in.
        Assert.All(mobs, m => Assert.True(m.Body.Y > m.Label.Bottom));
        Assert.Equal(6, mobs.Count(m => m.Label.IntersectsWith(new Rectangle(270, 505, 300, 120))));
    }

    [Fact]
    public void An_npc_is_no_mob()
    {
        using var frame = Screen(("npc.png", 1060, 255));
        Assert.Empty(ScreenMobs.Find(frame));
    }
}
