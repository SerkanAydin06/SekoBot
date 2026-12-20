using SekoBot.Bot;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

public class PickProbeTests
{
    private static WorldSnapshot World(params GroundItem[] drops) =>
        new(new Vec3(0, 0, 0), null, [], 0, "c2", Drops: drops) { Facing = 90 };

    [Fact]
    public void Tells_which_item_a_press_took()
    {
        var wanted = new GroundItem(1, new Vec3(27, 0, 0), 1) { Order = 4 };
        var junk = new GroundItem(2, new Vec3(0, 38, 0), 1234) { Order = 2 };
        var probe = new PickProbe();
        probe.Pressed(World(wanted, junk), 1, TimeSpan.Zero);
        Assert.Null(probe.Tick(World(wanted, junk), TimeSpan.FromMilliseconds(100)));
        Assert.Equal("🔬 Z 1× 200 ms: *1:27/-90°/4 1234:38/0°/2+", probe.Tick(World(wanted), TimeSpan.FromMilliseconds(200)));
        Assert.Null(probe.Tick(World(wanted), TimeSpan.FromMilliseconds(300)));
    }

    [Fact]
    public void A_lone_item_picked_up_is_not_worth_a_line()
    {
        var probe = new PickProbe();
        probe.Pressed(World(new GroundItem(1, new Vec3(27, 0, 0), 1)), 1, TimeSpan.Zero);
        Assert.Null(probe.Tick(World(), TimeSpan.FromMilliseconds(200)));
    }
}
