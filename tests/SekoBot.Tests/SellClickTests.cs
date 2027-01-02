using SekoBot.Bot;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

public class SellClickTests
{
    private static readonly Vec3 Npc = new(1000, 2000, 100);

    [Fact]
    public void Nobody_on_the_shopkeeper_its_middle_is_clicked()
    {
        Assert.Equal((0, 0), BotEngine.FreeSideOfNpc(Npc, [], 0));
        Assert.Equal((0, 0), BotEngine.FreeSideOfNpc(Npc, [new(1000 + BotEngine.OnNpc + 1, 2000, 100)], 3));
    }

    [Fact]
    public void Somebody_on_it_the_other_side_is_clicked()
    {
        var (x, y) = BotEngine.FreeSideOfNpc(Npc, [new(1040, 2000, 100)], 0);
        Assert.Equal(-BotEngine.NpcBody, x, 3);
        Assert.Equal(0, y, 3);
        // Three tries, three places, all on its body and away from the player.
        var places = Enumerable.Range(0, 3).Select(t => BotEngine.FreeSideOfNpc(Npc, [new(1040, 2000, 100)], t)).ToList();
        Assert.Equal(3, places.Distinct().Count());
        Assert.All(places, p => Assert.True(p.X < 0 && Math.Sqrt(p.X * p.X + p.Y * p.Y) <= BotEngine.NpcBody + 0.01));
    }
}
