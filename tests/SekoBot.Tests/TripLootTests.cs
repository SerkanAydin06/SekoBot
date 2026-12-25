using SekoBot.Bot;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

public class TripLootTests
{
    private static WorldSnapshot World(params WorldMob[] mobs) => new(new Vec3(0, 0, 0), null, mobs, 0, "c2");

    [Fact]
    public void Gear_by_the_way_is_left_where_mobs_are()
    {
        var item = new GroundItem(1, new Vec3(1000, 0, 0), 3080, 1);
        var mob = new WorldMob(1, 101, "Kaplan", 18, 300, 585, new Vec3(1400, 0, 0));
        Assert.True(BotEngine.FreeWay(World(), item));
        Assert.False(BotEngine.FreeWay(World(mob), item));                                                     // asleep beside it
        Assert.True(BotEngine.FreeWay(World(mob with { Hp = 0 }), item));
        Assert.True(BotEngine.FreeWay(World(mob with { Position = new Vec3(2500, 0, 0) }), item));
        Assert.False(BotEngine.FreeWay(World(mob with { Position = new Vec3(2500, 0, 0), AttacksMe = true }), item)); // after us
    }

    [Fact]
    public void It_is_stood_within_the_reach_of_the_key()
    {
        for (int round = 0; round < 3; round++)
            Assert.InRange(BotEngine.TripStand(round), 20, 80);
        Assert.True(BotEngine.TripStand(1) < BotEngine.TripStand(0));
    }
}
