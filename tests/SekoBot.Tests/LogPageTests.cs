using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class LogPageTests
{
    [Fact]
    public void Few_lines_all_shown_from_the_top()
    {
        Assert.Equal((0, 2, 0), SidePanel.LogPage([20, 20, 20], 100, 5));
    }

    [Fact]
    public void Following_shows_the_newest_page()
    {
        var h = Enumerable.Repeat(20f, 30).ToList();
        Assert.Equal((25, 29, 0), SidePanel.LogPage(h, 100, 0));
    }

    [Fact]
    public void Going_up_keeps_a_full_page_down_to_the_oldest()
    {
        var h = Enumerable.Repeat(20f, 30).ToList();
        Assert.Equal((20, 24, 5), SidePanel.LogPage(h, 100, 5));
        // As far up as it goes: the oldest five lines, not one line alone.
        Assert.Equal((0, 4, 25), SidePanel.LogPage(h, 100, 999));
    }
}
