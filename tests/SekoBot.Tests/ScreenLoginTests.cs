using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The game's login screen told from the picture (the connection lost: back to it).</summary>
public class ScreenLoginTests
{
    [Fact]
    public void The_login_button_is_found_on_the_login_screen()
    {
        using var frame = ScreenWindowTests.Screen(("giris-ekrani.png", 1150, 150));
        var button = ScreenLogin.Button(frame);
        Assert.NotNull(button);
        var middle = new Point(button.Value.Left + button.Value.Width / 2, button.Value.Top + button.Value.Height / 2);
        // "Giriş Yap" drawn at about (1344, 777).
        Assert.InRange(middle.X, 1310, 1380);
        Assert.InRange(middle.Y, 760, 795);
    }

    [Fact]
    public void The_login_button_is_found_in_a_smaller_game_window()
    {
        // 2026-12-11 10:36: the server's upkeep, the game back at its login in a 1204×688 window; not seen, the bot
        // pressed on for many minutes. (The user name blanked out.)
        using var bmp = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Ekran", "giris-ekrani-kucuk.png"));
        using var full = new Bitmap(bmp.Width, bmp.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(full))
            g.DrawImageUnscaled(bmp, 0, 0);
        var data = full.LockBits(new Rectangle(0, 0, full.Width, full.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        var bytes = new byte[full.Width * full.Height * 4];
        System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        full.UnlockBits(data);
        using var frame = SekoBot.Capture.Frame.FromArray(full.Width, full.Height, bytes);
        // As the bot asks (its red banners were taken for an HP bar, and the login wasn't looked for then).
        var button = SekoBot.Bot.BotEngine.LoginButtonIn(frame);
        Assert.NotNull(button);
        var middle = new Point(button.Value.Left + button.Value.Width / 2, button.Value.Top + button.Value.Height / 2);
        // "Giriş Yap" drawn at about (1057, 536).
        Assert.InRange(middle.X, 1020, 1095);
        Assert.InRange(middle.Y, 520, 552);
    }

    [Theory]
    [InlineData("buyuk-harita-2.png")]
    [InlineData("buyuk-harita-3.png")]
    [InlineData("envanter-iksirler.png")]
    [InlineData("envanter-zirhlar.png")]
    [InlineData("esc-menusu.png")]
    [InlineData("satici-dukkan-2.png")]
    public void Nothing_in_the_play_is_taken_for_the_login_screen(string file)
    {
        using var frame = ScreenWindowTests.Screen((file, 0, 0));
        Assert.Null(ScreenLogin.Button(frame));
        Assert.Null(ScreenLogin.Fields(frame));
    }

    [Theory]
    [InlineData(0, 0, 1204, 688)] // the game's own picture
    [InlineData(300, 180, 1920, 1080)] // a desktop with the game on it
    public void The_account_boxes_are_painted_over_before_a_picture_leaves(int x, int y, int width, int height)
    {
        using var bmp = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Ekran", "giris-ekrani-kucuk.png"));
        using var full = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(full))
            g.DrawImage(bmp, new Rectangle(x, y, bmp.Width, bmp.Height));
        byte[] jpeg = UI.ScreenAsk.Jpeg(full, 1600), big = UI.MainForm.ScreenshotJpeg(full);
        if (Environment.GetEnvironmentVariable("SHOT") is { } folder)
            File.WriteAllBytes(Path.Combine(folder, $"giris-{width}.jpg"), jpeg);
        foreach (byte[] one in new[] { jpeg, big })
        {
            using var sent = new Bitmap(new MemoryStream(one));
            double k = (double)sent.Width / width;
            // Inside the name's and the password's boxes: one dark colour, nothing written.
            foreach (var (px, py) in new[] { (980, 205), (1000, 205), (1057, 205), (980, 270), (1000, 270), (1057, 270) })
            {
                var c = sent.GetPixel((int)((x + px) * k), (int)((y + py) * k));
                Assert.True(c.R < 45 && c.G < 45 && c.B < 45, $"{px},{py}: {c}");
            }
        }
    }
}
