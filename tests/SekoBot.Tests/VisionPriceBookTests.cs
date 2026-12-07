using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The seller's real prices (<see cref="VisionPriceBook"/>), kept from its "sell?" question.</summary>
public class VisionPriceBookTests
{
    [Fact]
    public void The_sellers_price_for_one_is_kept_by_the_name_with_its_upgrade()
    {
        VisionPriceBook.NoFile = true;
        VisionPriceBook.Learn("Test Kılıcı+1", 1, 1100);
        VisionPriceBook.Learn("Test Derisi", 4, 400);
        Assert.Equal(1100, VisionPriceBook.Price("Test Kılıcı+1"));
        Assert.Null(VisionPriceBook.Price("Test Kılıcı+2"));
        Assert.Equal(100, VisionPriceBook.Price("test derisi"));
        Assert.Equal((100L, true), VisionPriceBook.ShopPrice("Test Derisi"));
    }
}
