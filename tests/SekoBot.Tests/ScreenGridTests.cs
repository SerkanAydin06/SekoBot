using System.Drawing;
using System.Drawing.Imaging;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class ScreenGridTests
{
    private static byte[] Screen(int w, int h, Color color)
    {
        using var b = new Bitmap(w, h);
        using (var g = Graphics.FromImage(b))
            g.Clear(color);
        using var to = new MemoryStream();
        b.Save(to, ImageFormat.Png);
        return to.ToArray();
    }

    [Fact]
    public void ScreensStandSideBySide()
    {
        byte[] made = ScreenGrid.Make([("Ali", "Sv 20 · Farm", Screen(1280, 720, Color.Red)), ("Can", "", Screen(1024, 640, Color.Blue)), ("Veli", "", Screen(1280, 720, Color.Lime)), ("Bozuk", "", [1, 2, 3])])!;
        using var picture = new Bitmap(new MemoryStream(made));
        Assert.True(picture.Width > 1900);
        Assert.True(picture.GetPixel(400, 300) is { R: > 200, B: < 60 });
        Assert.True(picture.GetPixel(1400, 300) is { B: > 200, R: < 60 });
        Assert.True(picture.GetPixel(400, picture.Height - 200) is { G: > 200, R: < 60 });
        Assert.Null(ScreenGrid.Make([("Bozuk", "", [1, 2, 3])]));
    }
}
