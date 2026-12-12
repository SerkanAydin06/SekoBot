using SekoBot.Bot;
using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The potions by the picture: counted, the empty quick slot filled from the bag.</summary>
public class VisionPotionsTests
{
    /// <summary>The frame with quick slot 1 painted over (empty).</summary>
    private static Frame EmptySlot(Frame frame, int slot)
    {
        var box = ScreenPotions.QuickBox(frame.Width, frame.Height, slot);
        for (int y = box.Top; y < box.Bottom; y++)
            for (int x = box.Left; x < box.Right; x++)
            {
                int i = y * frame.Stride + x * 4;
                frame.Data[i] = frame.Data[i + 1] = frame.Data[i + 2] = 20;
            }
        return frame;
    }

    [Fact]
    public void A_stack_whose_number_is_not_read_does_not_leave_the_potions_unknown()
    {
        // 2026-12-13: on the second page an item with red in it taken for a potion with no number: the potions never known,
        // none bought at the shop with 100 left. The stacks read counted.
        var p = new BotProfile();
        var potions = new VisionPotions(() => p, _ => { }, [false, false, true, true]);
        using var first = ScreenWindowTests.Screen(("envanter-iksir-100.png", 1150, 150));
        using var second = ScreenWindowTests.Screen(("envanter-iksir-sayisiz.png", 1150, 150));
        Assert.Null(ScreenPotions.InventoryPage(second).Hp);
        potions.PageSeen(0, first);
        potions.PageSeen(1, second);
        Assert.Equal(102, potions.Left(PotionKind.Hp));
    }

    [Fact]
    public void An_empty_potion_slot_gets_a_potion_dragged_from_the_bag()
    {
        var p = new BotProfile();
        var said = new List<string>();
        var potions = new VisionPotions(() => p, said.Add, [false, true, true, true]);
        using var empty = EmptySlot(ScreenWindowTests.Screen(("envanter-iksirler.png", 0, 0)), 0);
        using var full = ScreenWindowTests.Screen(("envanter-iksirler.png", 0, 0));
        Assert.Equal(PotionKind.None, ScreenPotions.Quick(empty, 0));
        Assert.Equal(PotionKind.Hp, ScreenPotions.Quick(full, 0));
        var frame = empty;
        var all = new List<BotAction>();
        potions.Start(TimeSpan.Zero, PotionKind.Hp, 0, inventoryOpen: true);
        for (double t = 0; t < 15 && potions.Active; t += 0.25)
        {
            var acts = potions.Tick(frame, TimeSpan.FromSeconds(t));
            all.AddRange(acts);
            if (acts.Any(a => a is MouseDragAction))
                frame = full;
        }
        Assert.False(potions.Active);
        var drag = Assert.Single(all.OfType<MouseDragAction>());
        // From the first red stack (row 1, column 2) onto slot 1.
        Assert.Equal(ScreenInventory.Middle(1558, 1000, 0, 1), drag.From);
        Assert.Equal(ScreenPotions.QuickMiddle(1558, 1000, 0), drag.To);
        Assert.Contains(said, s => s.Contains("1 numaralı yere kondu"));
        // Open before: left open (no I pressed), and counted meanwhile.
        Assert.DoesNotContain(all, a => a is KeyTapAction k && k.Key == p.Keys.Inventory);
        Assert.Equal(584, potions.Left(PotionKind.Hp));
        potions.Drunk(PotionKind.Hp);
        Assert.Equal(583, potions.Left(PotionKind.Hp));
        Assert.True(potions.HpUsed);
    }
}
