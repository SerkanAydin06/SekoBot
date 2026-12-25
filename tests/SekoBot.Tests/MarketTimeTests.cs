using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

public class MarketTimeTests
{
    [Fact]
    public void The_time_is_told_a_shop_the_longest_first()
    {
        var time = new MarketTime();
        Assert.Null(time.Tell());
        for (int i = 0; i < 2; i++)
        {
            time.Read();
            time.Add("okuma", 0.5);
            time.Add("yürüme", 2);
        }
        time.Missed();
        string line = time.Line(10)!;
        Assert.Contains("5", line);
        Assert.Contains("(2 dükkân, 1 açılmayan tıklama)", line);
        Assert.True(line.IndexOf("yürüme", StringComparison.Ordinal) < line.IndexOf("okuma", StringComparison.Ordinal));
        Assert.EndsWith((2.5).ToString("0.0"), line);
        Assert.Null(time.Line(10)); // begun anew
    }
}
