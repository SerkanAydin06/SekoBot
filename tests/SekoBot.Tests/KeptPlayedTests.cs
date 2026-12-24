using Xunit;
using SekoBot.Bot;

namespace SekoBot.Tests;

public class KeptPlayedTests
{
    [Theory]
    [InlineData(45, 45)]
    [InlineData(0, 0)]
    [InlineData(119.6, 0)] // the break was being taken: not again right after it
    [InlineData(130, 0)]
    public void The_time_to_the_next_break_goes_on_after_an_update(double kept, double expected) =>
        Assert.Equal(TimeSpan.FromMinutes(expected), BotEngine.GoOnPlayed(TimeSpan.FromMinutes(kept), 120));
}
