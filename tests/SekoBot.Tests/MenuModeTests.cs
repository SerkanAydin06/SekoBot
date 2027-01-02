using System.Windows.Forms;
using SekoBot.Bot;
using SekoBot.Native;
using Xunit;

namespace SekoBot.Tests;

public class MenuModeTests
{
    [Fact]
    public void Something_else_is_pressed_while_alt_is_down()
    {
        var keys = MenuMode.AltTap().Select(k => (k.u.ki.wVk, Up: k.u.ki.dwFlags == Win32.KEYEVENTF_KEYUP)).ToList();
        Assert.Equal((0x12, false), keys[0]);
        Assert.Equal((0x12, true), keys[^1]);
        Assert.Equal(2, keys[1..^1].Count(k => k.wVk != 0x12));
    }

    [Fact]
    public void A_window_left_in_its_menu_is_freed_after_a_while_and_told_once()
    {
        static TimeSpan At(double s) => TimeSpan.FromSeconds(s);
        var rescue = new MenuRescue();
        Assert.Equal((false, false), rescue.Tick(At(0), false));
        Assert.Equal((false, false), rescue.Tick(At(2), true));
        Assert.Equal((false, false), rescue.Tick(At(10), true));
        Assert.Equal((true, true), rescue.Tick(At(12), true));
        Assert.Equal((true, false), rescue.Tick(At(14), true));
        Assert.Equal((false, false), rescue.Tick(At(16), false));
        // The user's own look into the menu, closed in time: left alone.
        Assert.Equal((false, false), rescue.Tick(At(20), true));
        Assert.Equal((false, false), rescue.Tick(At(25), false));
        Assert.Equal((false, false), rescue.Tick(At(31), true));
    }

    [Fact]
    public void A_real_window_stands_in_its_menu_and_goes_on_when_it_is_ended()
    {
        nint window = 0;
        using var shown = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            // A plain Windows window like the game's: a Form keeps the Alt menu to itself.
            var plain = new NativeWindow();
            plain.CreateHandle(new CreateParams { Caption = "menu", X = -3000, Y = -3000, Width = 300, Height = 200, Style = 0x10CF0000 });
            window = plain.Handle;
            shown.Set();
            Application.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(shown.Wait(10_000));
        try
        {
            Assert.False(MenuMode.On(window));
            // Another window coming to the front just then ends the menu (the test failed now and then for it): asked for again.
            bool stands = false;
            for (int ask = 0; ask < 8 && !stands; ask++)
            {
                Win32.PostMessage(window, 0x0112, 0xF100, 0); // WM_SYSCOMMAND, SC_KEYMENU: what an Alt let go in it does
                if (!SpinWait.SpinUntil(() => MenuMode.On(window), 1000))
                    continue;
                Thread.Sleep(500);
                stands = MenuMode.On(window); // it doesn't end by itself
            }
            Assert.True(stands, "never left standing in the menu");
            MenuMode.End(window);
            Assert.True(SpinWait.SpinUntil(() => !MenuMode.On(window), 5000), "still in the menu");
        }
        finally
        {
            Win32.PostMessage(window, 0x0012, 0, 0); // WM_QUIT
            thread.Join(5000);
        }
    }
}
