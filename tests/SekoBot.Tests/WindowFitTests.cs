using System.Drawing;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class WindowFitTests
{
    [Fact]
    public void FitsWholeWhenTheScreenIsBigEnough() =>
        Assert.Equal(new Size(991, 773), MainForm.FitSize(new Size(991, 773), new Size(1920, 1040), 17, 17));

    [Fact]
    public void ShorterScreenCutsTheHeightAndMakesRoomForTheScrollBar() =>
        // 1366×768 laptop: the bottom scrolls, the width grows by the scroll bar (no sideways scrolling).
        Assert.Equal(new Size(1008, 728), MainForm.FitSize(new Size(991, 773), new Size(1366, 728), 17, 17));

    [Fact]
    public void NarrowAndShortScreenCutsBoth() =>
        Assert.Equal(new Size(1000, 700), MainForm.FitSize(new Size(1239, 966), new Size(1000, 700), 21, 21));

    [Fact]
    public void FullHdScreenMakesTheWindowBigger()
    {
        // 1920×1080 (work area 1032 high): about three quarters of the height, the text easier to read.
        float zoom = MainForm.ComfortZoom(new SizeF(1001, 640), new Size(1920, 1032));
        Assert.InRange(zoom, 1.15f, 1.25f);
    }

    [Fact]
    public void BigScreenStopsAtOneAndAHalfTimes() =>
        // 4K at 100 %: not past 1.6 times.
        Assert.Equal(1.6f, MainForm.ComfortZoom(new SizeF(1001, 640), new Size(3840, 2120)));

    [Fact]
    public void SmallLaptopShrinksTheWindowToFitInsteadOfScrolling()
    {
        // 1366×768 with a high-DPI window (1239×800): all of it shows, a little smaller.
        float zoom = MainForm.ComfortZoom(new SizeF(1239, 800), new Size(1366, 728));
        Assert.True(zoom < 1f);
        Assert.True(800 * zoom <= 728 && 1239 * zoom <= 1366);
    }

    [Fact]
    public void ScreenJustRightLeavesTheSizeAlone() =>
        Assert.Equal(1f, MainForm.ComfortZoom(new SizeF(1001, 700), new Size(1366, 728)));
}
