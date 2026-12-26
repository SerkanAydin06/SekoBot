using SekoBot.Bot;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

public class KeptWayTests
{
    private static readonly MapTerrain Map = new("deneme", [], DateTime.Now);
    private static readonly List<Vec3> Old = [new(0, 0, 0), new(5000, 0, 0), new(10000, 0, 0)];

    [Fact]
    public void The_way_is_not_left_for_a_much_longer_one()
    {
        var me = new Vec3(3000, 800, 0); // a little beside it, round some mobs
        List<Vec3> back = [new(-9000, 0, 0), new(10000, 9000, 0), new(10000, 0, 0)];
        Assert.Equal([new Vec3(5000, 0, 0), new Vec3(10000, 0, 0)], Map.KeptWay(me, Old, back, [], null));
        Assert.NotNull(Map.KeptWay(me, Old, null, [], null)); // none found from here
    }

    [Fact]
    public void A_way_about_as_long_or_shorter_is_taken()
    {
        var me = new Vec3(3000, 800, 0);
        Assert.Null(Map.KeptWay(me, Old, [new(6000, 1500, 0), new(10000, 0, 0)], [], null));
        Assert.Null(Map.KeptWay(me, Old, [new(10000, 0, 0)], [], null));
        Assert.Null(Map.KeptWay(me, [], [new(10000, 0, 0)], [], null));
    }

    [Fact]
    public void Far_away_from_the_old_way_the_new_one_is_taken()
    {
        List<Vec3> longer = [new(3000, 30000, 0), new(10000, 0, 0)];
        Assert.Null(Map.KeptWay(new Vec3(3000, 9000, 0), Old, longer, [], null));
    }

    [Theory]
    [InlineData(1, true, true)]   // a mob in the way: it moves on
    [InlineData(2, true, true)]
    [InlineData(3, true, false)]  // still there: any other way
    [InlineData(1, false, true)]
    [InlineData(2, false, false)] // the ground itself: a way round it is needed
    public void Held_up_the_way_is_kept_at_first(int atSpot, bool someone, bool kept) =>
        Assert.Equal(kept, BotEngine.KeepsWay(atSpot, someone));
}
