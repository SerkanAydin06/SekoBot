using System.Drawing.Imaging;
using SekoBot.Capture;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The game's bag-full warning in the chat, from the picture: a piece of a real game screen laid where it was.</summary>
public class ScreenChatTests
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
    public void The_bag_full_line_is_seen_where_it_was_and_lower()
    {
        using var frame = Screen(("sohbet-canta-dolu.png", 376, 836));
        Assert.True(ScreenChat.BagFull(frame));
        using var lower = Screen(("sohbet-canta-dolu.png", 376, 920));
        Assert.True(ScreenChat.BagFull(lower));
    }

    [Fact]
    public void Another_yellow_line_or_none_is_not_it()
    {
        using var shorter = Screen(("sohbet-sari-kisa.png", 376, 836));
        Assert.False(ScreenChat.BagFull(shorter));
        using var none = Screen();
        Assert.False(ScreenChat.BagFull(none));
        // The line out of the chat (over the game's world): not it.
        using var elsewhere = Screen(("sohbet-canta-dolu.png", 600, 300));
        Assert.False(ScreenChat.BagFull(elsewhere));
    }
}
