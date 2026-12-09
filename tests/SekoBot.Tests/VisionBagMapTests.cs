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
    public void The_names_of_the_bots_items_are_kept_over_a_restart()
    {
        // 2026-12-09: after an update the bot's items glowed in the bag (new ones do till pointed at), their pictures
        // weren't known: shown as coloured squares, nothing known of them. Their names are kept in a file now.
        var map = Looked(10, 0);
        Assert.Equal(1, map.Picked("Yüzük+3", Ring));
        var names = map.BotNames;
        Assert.Equal("Yüzük", names[10]);
        var again = new VisionBagMap { BotSlots = map.BotSlots, BotNames = names };
        again.Seen(0, Page(11));
        again.Seen(1, Page(0));
        again.Lock(2);
        again.Lock(3);
        Assert.Equal("Yüzük", again.Items()[10].Name);
        // Emptied meanwhile: no name there.
        var emptied = new VisionBagMap { BotSlots = map.BotSlots, BotNames = names };
        emptied.Seen(0, Page(10));
        Assert.Null(emptied.BotNames.GetValueOrDefault(10));
    }

    [Fact]
    public void An_item_picked_up_is_named_in_its_slot_till_its_picture_is_learnt()
    {
        var map = Looked(10, 0);
        Assert.Equal(1, map.Picked("Yüzük+0", Ring));
        // Slot 10 (row 1, column 4) now: the page as the map has it, the ring's name there.
        Assert.True(map.Agrees(0, (r, c) => r * 6 + c > 10));
        Assert.Equal("Yüzük", map.PlacedName(0, 1, 4));
        Assert.Null(map.PlacedName(0, 1, 3));
        // Something else came in too: not sure where the ring went.
        Assert.False(map.Agrees(0, (r, c) => r * 6 + c > 11));
        map.Learnt(0, 1, 4);
        Assert.Null(map.PlacedName(0, 1, 4));
        // A tall one: its upper slot only.
        Assert.Equal(2, map.Picked("Zırh+0", Armour));
        Assert.Equal("Zırh", map.PlacedName(0, 1, 5));
        Assert.Null(map.PlacedName(0, 2, 5));
    }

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

    private static readonly ItemInfo Hide = new(30001, "Ayı Ayak Derisi", "ITEM_MATERIAL", "", 300);

    [Fact]
    public void A_stack_fills_up_to_its_limit_then_a_new_one_starts()
    {
        var map = Looked(10, 48);
        Assert.Equal(1, map.Picked("Ayı Ayak Derisi", Hide, count: 150));
        Assert.Equal(0, map.Picked("Ayı Ayak Derisi", Hide, count: 50)); // 200: full
        Assert.Equal(1, map.Picked("Ayı Ayak Derisi", Hide, count: 3)); // a new stack
        var items = map.Items();
        Assert.Equal(("Ayı Ayak Derisi", 200), (items[10].Name, items[10].Count));
        Assert.Equal(("Ayı Ayak Derisi", 3), (items[11].Name, items[11].Count));
        // Over the limit at once: the stack filled, the rest in a new one.
        map = Looked(10, 48);
        map.Picked("Ayı Ayak Derisi", Hide, count: 190);
        Assert.Equal(1, map.Picked("Ayı Ayak Derisi", Hide, count: 15));
        Assert.Equal(200, map.Items()[10].Count);
        Assert.Equal(5, map.Items()[11].Count);
    }

    [Fact]
    public void A_tall_item_is_told_over_its_two_slots()
    {
        var map = Looked(10, 48);
        map.Picked("Zırh", Armour);
        var items = map.Items();
        Assert.True(items[10].Tall);
        Assert.False(items[16].Tall);
        Assert.Equal("Zırh", items[16].Name);
    }

    [Fact]
    public void A_tall_item_named_before_its_slots_were_seen_is_joined_once_they_are()
    {
        // After a start the slots' names come before the slots themselves are known (the side panel showed a spear as
        // two half items).
        ItemBook.Learn(new ItemInfo(3990, "Deneme Mızrağı+0", "ITEM_WEAPON", "WEAPON_TWO_HANDED", 400));
        var map = new VisionBagMap();
        map.Named(0, 1, 2, "Deneme Mızrağı", null);
        Assert.False(map.Items()[8].Tall);
        map.Seen(0, Page(20));
        map.Seen(1, Page(0));
        map.Lock(2);
        map.Lock(3);
        var items = map.Items();
        Assert.True(items[8].Tall);
        Assert.Equal("Deneme Mızrağı", items[14].Name);
        Assert.False(items[14].Tall);
        Assert.True(map.LowerHalf(0, 2, 2));
        Assert.False(map.LowerHalf(0, 1, 2));
    }

    [Fact]
    public void A_stack_seen_in_the_bag_is_picked_onto()
    {
        // The user's own stack known by its picture at a look (slot 3, 120 of them): the next one joins it.
        var map = Looked(10, 48);
        map.Named(0, 0, 3, "Ayı Ayak Derisi", 120);
        Assert.Equal(0, map.Picked("Ayı Ayak Derisi", Hide, count: 2));
        Assert.Equal(122, map.Items()[3].Count);
        Assert.Equal(38, map.Free);
    }

    [Fact]
    public void The_slot_a_picked_item_went_to_is_told()
    {
        // The side panel shows the item's picture there at once.
        var map = Looked(10, 48);
        map.Picked("Yüzük", Ring);
        Assert.Equal(10, map.LastSlot);
        map.Picked("Zırh", Armour);
        Assert.Equal(11, map.LastSlot);
        map.Picked("Kırmızı İksir (K)", Potion);
        map.Picked("Kırmızı İksir (K)", Potion); // onto its stack: no slot
        Assert.Equal(-1, map.LastSlot);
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

    [Fact]
    public void A_picked_item_judged_junk_shows_as_to_be_thrown_and_is_kept_so()
    {
        var map = Looked(10, 48);
        map.Picked("Yüzük", Ring, junk: true);
        map.Picked("Zırh", Armour);
        var slots = map.Slots()!;
        Assert.Equal(1, slots.Count(k => k == BotEngine.SlotKind.Throw));
        Assert.Equal(2, slots.Count(k => k == BotEngine.SlotKind.Bot));
        // Through the file and back.
        var again = Looked(13, 48);
        again.BotSlots = map.BotSlots;
        Assert.Equal(1, again.Slots()!.Count(k => k == BotEngine.SlotKind.Throw));
        // Judged again in the bag (kept after all).
        again.Judged(0, 1, 4, junk: false);
        Assert.Equal(0, again.Slots()!.Count(k => k == BotEngine.SlotKind.Throw));
    }
}
