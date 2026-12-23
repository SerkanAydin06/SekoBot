using Xunit;
using SekoBot.Bot;
using SekoBot.UI;

namespace SekoBot.Tests;

public class MarketWindowTests
{
    [Theory]
    [InlineData("", 0L)]
    [InlineData("4,5m", 4_500_000L)]
    [InlineData("4.5 milyon", 4_500_000L)]
    [InlineData("500 bin", 500_000L)]
    [InlineData("350k", 350_000L)]
    [InlineData("1.250.000", 1_250_000L)]
    [InlineData("2 milyar", 2_000_000_000L)]
    public void A_price_is_read_as_people_write_it(string text, long yang) => Assert.Equal(yang, YangText.Parse(text));

    [Theory]
    [InlineData("çok")]
    [InlineData("12x")]
    [InlineData("-5")]
    public void What_is_no_price_is_said_so(string text) => Assert.Null(YangText.Parse(text));

    [Fact]
    public void A_price_shown_is_read_back_the_same()
    {
        foreach (long yang in new[] { 1L, 999, 15_000, 1_250_000, 4_500_000, 2_000_000_000, 123_456_789 })
            Assert.Equal(yang, YangText.Parse(YangText.Show(yang)));
    }

    [Fact]
    public void A_price_is_told_against_the_market()
    {
        Assert.Equal("%42 ucuz", MarketForm.Verdict(-0.42, false).Text);
        Assert.Equal("≈ %30 pahalı", MarketForm.Verdict(0.3, true).Text);
        Assert.Equal("piyasada", MarketForm.Verdict(0.02, false).Text);
        Assert.Equal("1'den az", MarketForm.Each(0.33));
    }
}
