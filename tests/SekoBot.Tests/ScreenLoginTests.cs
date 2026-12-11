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
    }
}
