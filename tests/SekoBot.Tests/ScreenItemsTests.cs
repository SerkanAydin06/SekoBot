using System.Drawing.Imaging;
using SekoBot.Capture;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>Items on the ground found on screen by their names: pieces of a real game screen laid where they sat.</summary>
public class ScreenItemsTests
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
    public void Each_item_is_found_by_its_white_name_in_a_dark_box()
    {
        // Three "Yang", "Geniş kılıç+1", "Gök Mavisi Elbise+0" (its words not taken for two items).
        // (Laid higher than they were: the chat over the skill bar is left out.)
        using var frame = Screen(("esya-yang.png", 340, 560), ("esya-kilic.png", 1070, 465), ("esya-elbise.png", 980, 290));
        var items = ScreenItems.Find(frame);
        Assert.Equal(5, items.Count);
        Assert.Equal(3, items.Count(i => new Rectangle(340, 560, 200, 190).Contains(i.Spot)));
        Assert.Single(items, i => new Rectangle(980, 290, 150, 40).Contains(i.Spot));
    }

    [Fact]
    public void Mob_names_are_no_items()
    {
        using var frame = Screen(("mob-1.png", 270, 505), ("mob-2.png", 690, 250));
        Assert.Empty(ScreenItems.Find(frame));
    }
}
