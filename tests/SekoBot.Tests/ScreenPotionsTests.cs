using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The potions by the picture: the inventory's stacks and their counts, the quick slots, the shop's packs.</summary>
public class ScreenPotionsTests
{
    [Fact]
    public void The_inventory_potions_and_their_counts_are_read()
    {
        using var frame = ScreenWindowTests.Screen(("envanter-iksirler.png", 0, 0));
        // Page I: red 200, 200, 176 and a medium one of 8; blue 33 and a medium one alone (no number: one).
        Assert.Equal((PotionKind.None, (int?)null), ScreenPotions.Inventory(frame, 0, 0)); // pink: not HP / MP
        Assert.Equal((PotionKind.Hp, (int?)200), ScreenPotions.Inventory(frame, 0, 1));
        Assert.Equal((PotionKind.Hp, (int?)200), ScreenPotions.Inventory(frame, 0, 2));
        Assert.Equal((PotionKind.Hp, (int?)176), ScreenPotions.Inventory(frame, 0, 3));
        Assert.Equal((PotionKind.Mp, (int?)33), ScreenPotions.Inventory(frame, 0, 4));
        Assert.Equal((PotionKind.None, (int?)null), ScreenPotions.Inventory(frame, 0, 5)); // green
        Assert.Equal((PotionKind.Hp, (int?)8), ScreenPotions.Inventory(frame, 1, 4));
        Assert.Equal((PotionKind.Mp, (int?)1), ScreenPotions.Inventory(frame, 1, 5));
        Assert.Equal(((int?)584, (int?)34), ScreenPotions.InventoryPage(frame));
        Assert.Equal((0, 1), ScreenPotions.FindInInventory(frame, PotionKind.Hp));
    }

    [Fact]
    public void A_shining_stack_is_read_with_its_whole_number()
    {
        // Seen 2026-12-08: the red stack of 186 shining (just moved by the game) read as 1: the bot went to buy and,
        // the same read after buying, took it for not bought.
        using var frame = ScreenWindowTests.Screen(("envanter-parlak-186.png", 0, 0));
        Assert.Equal((PotionKind.Hp, (int?)186), ScreenPotions.Inventory(frame, 0, 0));
        // The red-orange orb lower down is no potion.
        Assert.Equal(PotionKind.None, ScreenPotions.Inventory(frame, 6, 1).Kind);
        Assert.Equal(((int?)186, (int?)496), ScreenPotions.InventoryPage(frame));
    }

    [Fact]
    public void Armour_with_red_or_blue_parts_is_no_potion()
    {
        // Seen: a blue robe "+1", a red one "+3" taken for potions by their colour alone.
        using var frame = ScreenWindowTests.Screen(("envanter-zirhlar.png", 0, 0));
        Assert.Equal(PotionKind.None, ScreenPotions.Inventory(frame, 5, 2).Kind);
        Assert.Equal(PotionKind.None, ScreenPotions.Inventory(frame, 6, 3).Kind);
        Assert.Equal(PotionKind.Hp, ScreenPotions.Inventory(frame, 3, 3).Kind);
    }

    [Fact]
    public void The_quick_slots_show_which_potion_is_on_them()
    {
        using var frame = ScreenWindowTests.Screen(("satici-dukkan-2.png", 0, 0));
        Assert.Equal(PotionKind.Hp, ScreenPotions.Quick(frame, 0));
        Assert.Equal(PotionKind.Mp, ScreenPotions.Quick(frame, 1));
        for (int i = 2; i < ScreenPotions.QuickSlots; i++)
            Assert.Equal(PotionKind.None, ScreenPotions.Quick(frame, i));
    }

    [Fact]
    public void The_shop_packs_are_read_with_their_size_and_count()
    {
        using var frame = ScreenWindowTests.Screen(("satici-dukkan-2.png", 0, 0));
        var packs = ScreenPotions.Shop(frame);
        string Of(PotionKind kind, int size) => string.Join(",", packs.Where(p => p.Kind == kind && p.Size == size).Select(p => p.Count));
        Assert.Equal("200,5,20", Of(PotionKind.Hp, 0));
        Assert.Equal("200,5,20", Of(PotionKind.Hp, 1));
        Assert.Equal("200,5,20", Of(PotionKind.Hp, 2));
        Assert.Equal("200,5,20", Of(PotionKind.Mp, 0));
        Assert.Equal("200,5,20", Of(PotionKind.Mp, 1));
        Assert.Equal("200,5,20", Of(PotionKind.Mp, 2));
        // The small red 200 pack is in the first row, fifth column.
        var first = packs.First(p => p.Kind == PotionKind.Hp && p.Size == 0 && p.Count == 200);
        Assert.InRange(first.Middle.X, 580, 600);
        Assert.InRange(first.Middle.Y, 180, 200);
    }
}
