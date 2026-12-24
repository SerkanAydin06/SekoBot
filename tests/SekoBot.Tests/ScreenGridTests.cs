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

    [Fact]
    public void TheBotsStandInOnePicture()
    {
        BotCard card = new("Ali", 20, "🛒 1. tur", Tone.Green, true, 0.5, 1, 3, 40, 40, 100, 5000, 700, 1, "30 dk", Mode: "Farm");
        byte[] made = BoardPicture.Make([new("Ali", card, TimeSpan.Zero), new("Can", card with { Name = "Can", Mode = "Pazar", Kills = 0, Hp = null, Shops = new(2, 1234, 4.2, 3, 1) }, TimeSpan.FromMinutes(9))], new Dictionary<string, SekoBot.Bot.Growth>(), new DateTime(2026, 1, 2, 3, 4, 5))!;
        using var picture = new Bitmap(new MemoryStream(made));
        Assert.Equal(ReportPicture.W, picture.Width);
        Assert.True(picture.Height > 600);
        Assert.Null(BoardPicture.Make([], new Dictionary<string, SekoBot.Bot.Growth>(), DateTime.Now));
        Assert.Equal("1. tur", BoardPicture.Plain("🛒 1. tur"));
    }
}
