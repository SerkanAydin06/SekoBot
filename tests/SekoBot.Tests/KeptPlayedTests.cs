using Xunit;
using SekoBot.Bot;
using SekoBot.Memory;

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

    [Fact]
    public void A_costume_given_by_the_game_is_no_junk()
    {
        SekoBot.Memory.ItemBook.Learn(new SekoBot.Memory.ItemInfo(97310, "Maske +", "ITEM_COSTUME", "COSTUME_HAIR", 0));
        SekoBot.Memory.ItemBook.Learn(new SekoBot.Memory.ItemInfo(97311, "Taş", "ITEM_MATERIAL", "", 10));
        var profile = new SekoBot.Config.BotProfile { LootOther = false };
        var mask = new SekoBot.Memory.InventoryItem(CharacterProgress.FirstBagSlot + 3, 97310, 1);
        var stone = mask with { Vnum = 97311 };
        HashSet<(int, int)> picked = [(mask.Slot, 97310), (stone.Slot, 97311)];
        Assert.False(BotEngine.ShouldThrow(mask, profile, picked));
        Assert.True(BotEngine.KeepPicked(mask, profile));
        Assert.True(BotEngine.ShouldThrow(stone, profile, picked));
        profile.LootThrow.Add(97310); // ticked "At" by the user: their choice
        Assert.True(BotEngine.ShouldThrow(mask, profile, picked));
        Assert.False(BotEngine.KeepPicked(mask, profile));
    }
}
