using SekoBot.Bot;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The bag's slots in GÖRÜNTÜ mode: by the looks at the inventory and the items picked up since.</summary>
public class VisionBagMapTests
{
    private static bool[,] Page(int taken)
    {
        var empty = new bool[8, 6];
        for (int i = 0; i < 48; i++)
            empty[i / 6, i % 6] = i >= taken;
        return empty;
    }

    private static VisionBagMap Looked(int takenFirst, int takenSecond)
    {
        var map = new VisionBagMap();
        map.Seen(0, Page(takenFirst));
        map.Seen(1, Page(takenSecond));
        map.Lock(2);
        map.Lock(3);
        return map;
    }

    private static readonly ItemInfo Armour = new(11200, "Zırh", "ITEM_ARMOR", "ARMOR_BODY", 1000);
    private static readonly ItemInfo Ring = new(15000, "Yüzük", "ITEM_ARMOR", "ARMOR_WRIST", 100);
    private static readonly ItemInfo Potion = new(27001, "Kırmızı İksir (K)", "ITEM_USE", "USE_POTION", 10);

    [Fact]
    public void A_tall_item_takes_two_slots_a_small_one_one()
    {
        var map = Looked(46, 48);
        Assert.Equal(2, map.Free);
        // The two free slots are in the last row: no room under them for a tall item.
        Assert.Equal(0, map.Picked("Zırh", Armour));
        Assert.Equal(2, map.Free);
        map = Looked(40, 48);
        Assert.Equal(8, map.Free);
        Assert.Equal(2, map.Picked("Zırh", Armour));
        Assert.Equal(6, map.Free);
        Assert.Equal(1, map.Picked("Yüzük", Ring));
        Assert.Equal(5, map.Free);
    }

    [Fact]
    public void Potions_after_the_first_join_their_stack()
    {
        var map = Looked(10, 48);
        Assert.Equal(1, map.Picked("Kırmızı İksir (K)", Potion));
        Assert.Equal(0, map.Picked("Kırmızı İksir (K)", Potion));
        Assert.Equal(37, map.Free);
    }

    [Fact]
    public void Not_looked_at_yet_nothing_is_known()
    {
        var map = new VisionBagMap();
        Assert.Equal(-1, map.Free);
        Assert.Equal(0, map.Picked("Yüzük", Ring));
        Assert.Null(map.Taken());
    }

    [Fact]
    public void A_thrown_item_frees_its_slots()
    {
        var map = Looked(48, 48);
        Assert.Equal(0, map.Free);
        map.Emptied(1, 2, 3, tall: true);
        Assert.Equal(2, map.Free);
        Assert.Equal(96, map.Taken()!.Length);
    }

    [Fact]
    public void Only_the_slots_the_bot_filled_are_its_own()
    {
        var map = Looked(10, 48);
        // The user's items: not the bot's.
        Assert.False(map.IsBot(0, 0, 0));
        Assert.Equal(2, map.Picked("Zırh", Armour)); // slot 10 and the one under it
        Assert.True(map.IsBot(0, 1, 4));
        Assert.True(map.IsBot(0, 2, 4));
        // A potion added to the user's stack: no slot of the bot's.
        Assert.Equal(1, map.Picked("Kırmızı İksir (K)", Potion));
        Assert.Equal(0, map.Picked("Kırmızı İksir (K)", Potion));
        Assert.Equal(3, map.BotCount);
        var slots = map.Slots()!;
        Assert.Equal(10 + 48, slots.Count(k => k == BotEngine.SlotKind.Kept));
        Assert.Equal(3, slots.Count(k => k == BotEngine.SlotKind.Bot));
        // Looked at again with the armour gone: not the bot's any more.
        var empty = Page(10);
        empty[1, 4] = empty[2, 4] = true;
        empty[1, 5] = false;
        map.Seen(0, empty);
        Assert.False(map.IsBot(0, 1, 4));
        Assert.True(map.IsBot(0, 1, 5));
    }
}
