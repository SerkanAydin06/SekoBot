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
