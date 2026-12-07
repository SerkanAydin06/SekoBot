using SekoBot.Bot;
using SekoBot.Memory;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The names of the items on the ground as Windows' reader reads them (seen on the user's screens) made items again.</summary>
public class GroundNamesTests
{
    public GroundNamesTests()
    {
        ItemBook.Learn(new ItemInfo(920010, "Savaş Tırpanı+0", "ITEM_WEAPON", "WEAPON_TWO_HANDED", 300));
        ItemBook.Learn(new ItemInfo(920011, "Savaş Tırpanı+1", "ITEM_WEAPON", "WEAPON_TWO_HANDED", 400));
        ItemBook.Learn(new ItemInfo(920012, "Taş Yelpaze+1", "ITEM_WEAPON", "WEAPON_BELL", 500));
    }

    [Theory]
    [InlineData("Savaş Tırpanı•C", "Savaş Tırpanı+0")]
    [InlineData("Savaş Tırpanı + 0", "Savaş Tırpanı+0")]
    [InlineData("Taş Yelpaze+l", "Taş Yelpaze+1")]
    [InlineData("  Taş Yelpaze+O. ", "Taş Yelpaze+0")]
    [InlineData("Kaplan Postu", "Kaplan Postu")]
    public void The_upgrade_read_wrong_is_made_a_digit_again(string read, string tidy) =>
        Assert.Equal(tidy, ScreenGroundNames.Tidy(read));

    [Fact]
    public void A_read_name_is_found_as_an_item_or_yang()
    {
        Assert.Equal("Savaş Tırpanı+0", BotEngine.GroundItem("Savaş Tırpanı•C")?.Name);
        Assert.True(BotEngine.GroundItem("Savaş Tırpanı+0")?.Sure);
        foreach (var yang in new[] { "Yang", "Yang Yang", "Y ang", "Yang / Yang", "102.966 Yang" })
            Assert.Equal("Yang", BotEngine.GroundItem(yang)?.Name);
        // Its upgrade unreadable: the item by its name alone, its upgrade unsure.
        var unsure = BotEngine.GroundItem("Savaş Tırpanı+Ş");
        Assert.Equal("Savaş Tırpanı+?", unsure?.Name);
        Assert.False(unsure?.Sure);
        // The game's own writing taken for a name: nothing.
        foreach (var other in new[] { "Lonca yok", "Hareket hızı", "538,244", "", "ı" })
            Assert.Null(BotEngine.GroundItem(other));
    }
}
