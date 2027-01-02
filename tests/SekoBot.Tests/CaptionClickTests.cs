using System.Drawing;
using SekoBot.Input;
using Xunit;

namespace SekoBot.Tests;

public class CaptionClickTests
{
    [Fact]
    public void The_title_bar_is_clicked_between_its_icon_and_its_buttons()
    {
        var window = new Rectangle(-7, 0, 1572, 1038);
        var spots = CaptionClick.Spots(window, new Point(1, 31));
        Assert.NotEmpty(spots);
        Assert.All(spots, s =>
        {
            Assert.InRange(s.X, window.Left + 60, window.Right - 200);
            Assert.InRange(s.Y, 8, 30); // not the edge that sizes the window, not the game itself
        });
        Assert.Empty(CaptionClick.Spots(new Rectangle(0, 0, 1920, 1080), new Point(0, 0))); // no title bar
    }

    [Fact]
    public void Why_it_was_left_out_is_told_once_a_minute()
    {
        string told = "";
        long at = 0;
        Assert.NotNull(CaptionClick.Tell("fare", ref told, ref at, 1_000));
        Assert.Null(CaptionClick.Tell("fare", ref told, ref at, 6_000));
        Assert.NotNull(CaptionClick.Tell("pencere", ref told, ref at, 7_000));
        Assert.NotNull(CaptionClick.Tell("pencere", ref told, ref at, 70_000));
    }

    [Fact]
    public void Two_tries_are_never_a_double_click()
    {
        Assert.True(CaptionClick.Due(-1, 10));
        Assert.False(CaptionClick.Due(1000, 1500));
        Assert.True(CaptionClick.Due(1000, 4000));
    }
}
