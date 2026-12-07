using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>Before the farm every window left open is found on the screen and closed with its own key.</summary>
public class StartClearTests
{
    private static readonly KeyBindings Keys = new();

    private static List<string> Open(string file, int x, int y)
    {
        using var frame = ScreenWindowTests.Screen((file, x, y));
        return [.. BotEngine.OpenWindows(frame, ScreenBars.Blurred(frame), Keys).Select(o => o.Name)];
    }

    [Fact]
    public void Each_window_left_open_is_found_with_its_own_key()
    {
        using (var frame = ScreenWindowTests.Screen(("envanter-penceresi.png", 1150, 150)))
        {
            var open = BotEngine.OpenWindows(frame, false, Keys);
            Assert.Contains(open, o => o.Name == "envanter" && o.Close is KeyTapAction { Key: var k } && k == Keys.Inventory);
        }
        using (var frame = ScreenWindowTests.Screen(("karakter-penceresi.png", 285, 250)))
            Assert.Contains(BotEngine.OpenWindows(frame, false, Keys), o => o.Name == "karakter penceresi" && o.Close is KeyTapAction { Key: var k } && k == Keys.Character);
        Assert.Contains("M haritası", Open("buyuk-harita.png", 1090, 140));
        using (var frame = ScreenWindowTests.Screen(("esc-menusu.png", 0, 0)))
            Assert.Contains(BotEngine.OpenWindows(frame, true, Keys), o => o.Name == "Esc menüsü" && o.Close is KeyTapAction { Key: var k } && k == Keys.CloseWindow);
    }

    [Fact]
    public void A_clear_play_screen_has_none()
    {
        using var frame = ScreenWindowTests.Screen();
        Assert.Empty(BotEngine.OpenWindows(frame, false, Keys));
    }
}
