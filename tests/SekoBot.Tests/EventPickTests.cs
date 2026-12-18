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
    }
}
