using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class NumbersTests
{
    [Theory]
    [InlineData(0, "0")]
    [InlineData(9_840, "9.840")]
    [InlineData(46_100, "46,1 bin")]
    [InlineData(99_960, "100 bin")]
    [InlineData(344_900, "345 bin")]
    [InlineData(999_600, "1 Mn")]
    [InlineData(1_264_000, "1,26 Mn")]
    [InlineData(-46_100, "-46,1 bin")]
    [InlineData(999_960_000, "1 Mr")]
    [InlineData(2_400_000_000, "2,4 Mr")]
    public void A_big_number_reads_the_same_in_every_window(long number, string text)
    {
        Assert.Equal(text, Numbers.Short(number));
        Assert.Equal(text, AllLogsForm.Big(number));
        Assert.Equal(text, HomePage.Brief(number));
        Assert.Equal(text, InsightForm.Short(number));
    }

    [Theory]
    [InlineData(46_100)]
    [InlineData(345_000)]
    [InlineData(1_260_000)]
    public void What_is_shown_can_be_typed_as_a_price(long price) => Assert.Equal(price, YangText.Parse(Numbers.Short(price)));
}
