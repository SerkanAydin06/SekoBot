using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class WorkGoingOnTests
{
    private const int Farm = 0, Market = 1, Fishing = 2;

    [Fact]
    public void The_work_is_what_runs()
    {
        Assert.Equal(Farm, MainForm.RunningWork(fishing: false, market: false, farm: true));
        Assert.Equal(Market, MainForm.RunningWork(fishing: false, market: true, farm: false));
        Assert.Equal(Fishing, MainForm.RunningWork(fishing: true, market: false, farm: false));
        Assert.Null(MainForm.RunningWork(fishing: false, market: false, farm: false));
    }

    [Fact]
    public void The_farm_is_gone_back_to_with_another_page_shown()
    {
        Assert.Equal(Farm, MainForm.WorkToGoOn(running: Farm, last: null, page: Market));
        // Thrown out of the game: nothing runs any more.
        Assert.Equal(Farm, MainForm.WorkToGoOn(running: null, last: Farm, page: Market));
    }

    [Fact]
    public void Nothing_run_yet_the_page_chosen_counts() =>
        Assert.Equal(Market, MainForm.WorkToGoOn(running: null, last: null, page: Market));
}
