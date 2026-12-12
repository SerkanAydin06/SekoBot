using SekoBot.Bot;
using SekoBot.Config;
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
    [InlineData("Demir Yelpaze+ü", "Demir Yelpaze+0")]
    public void The_upgrade_read_wrong_is_made_a_digit_again(string read, string tidy) =>
        Assert.Equal(tidy, ScreenGroundNames.Tidy(read));

    [Fact]
    public void A_name_that_may_be_the_start_of_a_longer_one_is_read_again()
    {
        // 2026-12-10: "Abanoz" of "Abanoz Kolye+0" taken for the stone, "Buz Yelpazesi" without its upgrade.
        ItemBook.Learn(new ItemInfo(920020, "Abanoz", "ITEM_METIN", "", 500));
        ItemBook.Learn(new ItemInfo(920021, "Abanoz Kolye+0", "ITEM_ARMOR", "ARMOR_NECK", 200));
        ItemBook.Learn(new ItemInfo(920022, "Buz Yelpazesi+0", "ITEM_WEAPON", "WEAPON_BELL", 500));
        ItemBook.Learn(new ItemInfo(920023, "Buz Yelpazesi", "ITEM_ETC", "", 10));
        Assert.True(BotEngine.CutShort("Abanoz"));
        Assert.True(BotEngine.CutShort("Buz Yelpazesi"));
        Assert.False(BotEngine.CutShort("Abanoz Kolye+0"));
        Assert.False(BotEngine.CutShort("Buz Yelpazesi+0"));
        Assert.False(BotEngine.CutShort("Yang"));
        // Its upgrade unread: read again too.
        Assert.True(BotEngine.CutShort("Buz Yelpazesi+?"));
        // The start cut off: the end of a longer name, taken for a dear one by the letters left.
        ItemBook.Learn(new ItemInfo(920024, "Siyah Kaplan Yelpazesi+0", "ITEM_WEAPON", "WEAPON_BELL", 120));
        ItemBook.Learn(new ItemInfo(920025, "Yılan yelpazesi+0", "ITEM_WEAPON", "WEAPON_BELL", 72000));
        Assert.True(BotEngine.CutShort("Ian Yelpazesi+0"));
        Assert.False(BotEngine.CutShort("Siyah Kaplan Yelpazesi+0"));
        Assert.False(BotEngine.CutShort("Yılan yelpazesi+0"));
        Assert.True(BotEngine.CutShort("Buz Yelpazesi+%"));
    }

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

    [Fact]
    public void Important_are_the_items_ticked_and_the_ones_worth_much()
    {
        ItemBook.Learn(new ItemInfo(920013, "Deneme Kolyesi+0", "ITEM_ARMOR", "ARMOR_NECK", 150000));
        ItemBook.Learn(new ItemInfo(920014, "Deneme İksiri (Ö)", "ITEM_USE", "USE_POTION", 90000));
        var p = new BotProfile { VisionKeepMinValue = 2000, VisionImportantValue = 20000 };
        Assert.Null(VisionItems.Important("Savaş Tırpanı+0", p));
        Assert.StartsWith("değeri 30", VisionItems.Important("Deneme Kolyesi+0", p));
        Assert.Null(VisionItems.Important("Deneme İksiri (Ö)", p)); // potions never
        p.VisionSellItems = ["Savaş Tırpanı"];
        Assert.Contains("Sat", VisionItems.Important("Savaş Tırpanı+1", p));
        // Thrown in the list: never important, whatever its worth; 0: only the ticked ones.
        p.VisionThrowItems = ["Deneme Kolyesi"];
        Assert.Null(VisionItems.Important("Deneme Kolyesi+0", p));
        p.VisionThrowItems = [];
        p.VisionImportantValue = 0;
        Assert.Null(VisionItems.Important("Deneme Kolyesi+0", p));
    }

    // 2026-12-13, a "Büyük Balta+1" on the ground (1558×1000): its box 81 px, then 114 px with the axe's picture by it,
    // then 81 again (the character walking); each time a new name not read was made of it, the axe never taken.
    [Theory]
    [InlineData(831, 345, 81, 18, 798, 345, 114, 18, true)]
    [InlineData(798, 345, 114, 18, 852, 357, 81, 18, true)]
    [InlineData(831, 345, 81, 18, 835, 346, 81, 18, true)]
    // Another name of another width near by: not it.
    [InlineData(831, 345, 81, 18, 700, 345, 114, 18, false)]
    [InlineData(831, 345, 81, 18, 831, 380, 40, 18, false)]
    [InlineData(831, 345, 81, 18, 798, 345, 114, 30, false)]
    public void A_names_box_with_the_items_picture_taken_in_is_the_same_name(int x, int y, int w, int hh, int x2, int y2, int w2, int h2, bool same)
    {
        Assert.Equal(same, BotEngine.SameBox(new(x, y, w, hh), new(x2, y2, w2, h2), 1000) != null);
    }
}
