using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

/// <summary>PARDUS closing by itself is opened again, but an error that comes back at once isn't looped on.</summary>
public class WatchdogTests
{
    private static readonly DateTime Now = new(2026, 11, 30, 22, 0, 0);

    [Fact]
    public void The_first_crash_is_opened_again()
    {
        Assert.True(Watchdog.MayRestart([], Now));
    }

    [Fact]
    public void Three_crashes_within_half_an_hour_stop_the_restarts()
    {
        Assert.True(Watchdog.MayRestart([Now.AddMinutes(-20), Now.AddMinutes(-5)], Now));
        Assert.False(Watchdog.MayRestart([Now.AddMinutes(-20), Now.AddMinutes(-10), Now.AddMinutes(-1)], Now));
    }

    [Fact]
    public void Old_crashes_no_longer_count()
    {
        Assert.True(Watchdog.MayRestart([Now.AddHours(-3), Now.AddHours(-2), Now.AddMinutes(-31)], Now));
    }

    [Fact]
    public void A_closing_is_told_with_its_reason()
    {
        Assert.Contains("Windows kapanıyor", Watchdog.ClosingText(System.Windows.Forms.CloseReason.WindowsShutDown));
        Assert.Contains("penceresi kapatıldı", Watchdog.ClosingText(System.Windows.Forms.CloseReason.UserClosing));
    }
}
