using Xunit;
using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Memory;

namespace SekoBot.Tests;

public class SellLootTests
{
    private const int Armour = 98501, Cheap = 98502, Bound = 98503;

    private static GroundItem On(int vnum) => new(vnum, new Vec3(0, 0, 0), vnum, 1);

    public SellLootTests()
    {
        ItemBook.Learn(new ItemInfo(Armour, "Gök Mavisi Takım+0", "ITEM_ARMOR", "ARMOR_BODY", 3000, 1, "ANTI_MUSA | ANTI_SURA"));
        ItemBook.Learn(new ItemInfo(Cheap, "Yay+0", "ITEM_WEAPON", "WEAPON_BOW", 400));
        ItemBook.Learn(new ItemInfo(Bound, "Bağlı Zırh+0", "ITEM_ARMOR", "ARMOR_BODY", 9000, 1, "ANTI_SELL"));
    }

    private static WorldSnapshot World(bool poor, int items = 1) =>
        new(new Vec3(0, 0, 0), null, [], 0, "c2")
        {
            SellLoot = poor,
            Progress = new CharacterProgress(0, 0, 0, [.. Enumerable.Range(CharacterProgress.FirstBagSlot, items).Select(s => new InventoryItem(s, 30070, 1))], [], InventoryEnd: 58),
        };

    [Theory]
    [InlineData(false, 999, true)]
    [InlineData(false, 1000, false)]
    [InlineData(true, 1000, true)]  // a potion drunk at the line doesn't turn it round
    [InlineData(true, 1249, true)]
    [InlineData(true, 1250, false)]
    public void Short_of_yang_ends_only_with_some_to_spare(bool was, long have, bool isShort) =>
        Assert.Equal(isShort, BotEngine.YangShort(was, have, 1000));

    [Fact]
    public void Potions_all_there_is_never_short() => Assert.False(BotEngine.YangShort(true, 0, 0));

    [Fact]
    public void Worth_selling_is_taken_only_while_yang_is_short()
    {
        var p = new BotProfile { PickUpDrops = true, LootEquipment = false, LootEquipmentMinGold = 3000, LootBonuses = [] };
        Assert.False(BotEngine.Takes(On(Armour), World(false), p));
        Assert.True(BotEngine.IsJunk(On(Armour), World(false), p, null));
        Assert.True(BotEngine.Takes(On(Armour), World(true), p));
        Assert.False(BotEngine.IsJunk(On(Armour), World(true), p, null));
        Assert.False(BotEngine.Takes(On(Cheap), World(true), p));  // 80 yang
        Assert.False(BotEngine.Takes(On(Bound), World(true), p));  // the shop doesn't take it
        Assert.False(BotEngine.Takes(On(Armour), World(true, items: 43), p)); // hardly any room
        p.LootSkip = [Armour];
        Assert.False(BotEngine.Takes(On(Armour), World(true), p)); // the user's own "Alma" wins
    }

    [Fact]
    public void Short_of_yang_means_short_of_300_of_each()
    {
        Assert.Equal(285 * 30 + 300 * 120, BotEngine.PotionsCost(15, 0, 1000, 30, 120));
        Assert.Equal(0, BotEngine.PotionsCost(863, 1050, 1000, 30, 120));
        Assert.Equal(50 * 30, BotEngine.PotionsCost(50, 100, 100, 30, 120)); // a smaller target of the user's
    }
}
