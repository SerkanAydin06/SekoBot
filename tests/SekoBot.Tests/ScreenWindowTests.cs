using System.Drawing.Imaging;
using SekoBot.Capture;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The game's own windows opened by the bot: the inventory (I) and the character window (C), from real pictures.</summary>
public class ScreenWindowTests
{
    private const int W = 1558, H = 1000;

    private static Frame Screen(params (string File, int X, int Y)[] pieces)
    {
        using var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(40, 70, 30));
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
    public void The_inventory_shows_which_slots_are_free()
    {
        using var open = Screen(("envanter-penceresi.png", 1150, 150));
        var empty = ScreenInventory.Read(open)!;
        Assert.Equal(5, ScreenInventory.Free(empty));
        Assert.True(empty[6, 5]);
        Assert.True(empty[7, 0]);
        Assert.False(empty[7, 1]);
        Assert.False(empty[0, 0]);
        using var closed = Screen(("karakter-penceresi.png", 285, 250));
        Assert.Null(ScreenInventory.Read(closed));
    }

    [Fact]
    public async Task The_character_window_gives_the_name_level_and_exp()
    {
        // Only with Windows' Turkish text reader (the build machine may have another, reading otherwise).
        if (ChatText.Engine?.RecognizerLanguage.LanguageTag.StartsWith("tr", StringComparison.OrdinalIgnoreCase) != true)
            return;
        using var frame = Screen(("karakter-penceresi.png", 285, 250));
        var pieces = ScreenCharacter.Cut(frame);
        var sheet = await ScreenCharacter.Read(pieces);
        Assert.NotNull(sheet);
        Assert.Equal("HaViTi", sheet!.Name);
        Assert.Equal(9, sheet.Level);
        Assert.Equal(22779, sheet.Exp);
        Assert.Equal(15237, sheet.Needed);
    }
}
