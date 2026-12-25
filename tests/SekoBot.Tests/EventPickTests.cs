using SekoBot.Bot;
using SekoBot.Config;
using Xunit;

namespace SekoBot.Tests;

public class EventPickTests
{
    [Fact]
    public void KnownEventItemsAreTickedOnceNewOnesAlways()
    {
        var p = new BotProfile { LootPick = [1], LootSkip = [50017] };
        Assert.True(BotEngine.TickEventItems(p, [], [50016, 50017, 50018]));
        Assert.Equal([1, 50016, 50018], p.LootPick);
        // Unticked by the user later: not ticked again; a new event item is.
        p.LootPick = [1];
        Assert.False(BotEngine.TickEventItems(p, [], [50016, 50017, 50018]));
        Assert.True(BotEngine.TickEventItems(p, [50099], [50016, 50017, 50018, 50099]));
        Assert.Equal([1, 50099], p.LootPick);
        // Numbers that are no items (the game's list read half filled) go again.
        p.LootPick = [1, 1288875312, 50099];
        Assert.True(BotEngine.TickEventItems(p, [], []));
        Assert.Equal([1, 50099], p.LootPick);
        Assert.False(BotEngine.TickEventItems(p, [], []));
    }

    [Theory]
    [InlineData(50016, true)]
    [InlineData(998, false)]        // a weapon's number, no such item
    [InlineData(37, false)]         // a sword
    [InlineData(1, false)]
    [InlineData(1288875312, false)]
    [InlineData(-5, false)]
    public void Only_a_real_item_that_is_no_gear_can_be_an_events(int vnum, bool can) => Assert.Equal(can, Memory.Loot.CanBeEvent(vnum));

    [Fact]
    public void An_event_read_half_filled_has_impossible_times()
    {
        var now = new DateTime(2026, 12, 25, 7, 0, 0);
        Assert.True(Memory.GameWorldReader.EventTimes(now.AddDays(-20).Ticks, now.AddDays(10).Ticks, now));
        Assert.False(Memory.GameWorldReader.EventTimes(1, now.Ticks, now));
        Assert.False(Memory.GameWorldReader.EventTimes(now.Ticks, now.Ticks, now));
        Assert.False(Memory.GameWorldReader.EventTimes(now.Ticks, DateTime.MaxValue.Ticks, now));
    }
}
