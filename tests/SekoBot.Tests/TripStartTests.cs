using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>
/// A trip to the seller: the windows left open (the bag look's inventory) closed before the M map; the little map's place
/// standing still while the M map shows the walk put right by the M map (2026-12-13 18:06: 13 minutes "stuck", given up).
/// </summary>
public class TripStartTests
{
    private static readonly KeyBindings Keys = new();

    [Fact]
    public void The_inventory_left_open_is_closed_before_the_trip_and_the_M_map_is_left_to_the_trip()
    {
        using (var frame = ScreenWindowTests.Screen(("envanter-penceresi.png", 1150, 150)))
            Assert.Contains(BotEngine.TripWindows(frame, false, Keys), o => o.Name == "envanter" && o.Close is KeyTapAction { Key: var k } && k == Keys.Inventory);
        using (var frame = ScreenWindowTests.Screen(("buyuk-harita.png", 1090, 140)))
            Assert.DoesNotContain(BotEngine.TripWindows(frame, false, Keys), o => o.Name == "M haritası");
        using (var clear = ScreenWindowTests.Screen())
            Assert.Empty(BotEngine.TripWindows(clear, false, Keys));
    }

    [Fact]
    public void The_little_map_standing_still_while_the_M_map_walks_on_is_put_where_the_M_map_says()
    {
        // 20 m walked by the M map, the little map's place where it was: frozen, put 20 m on (~30 px at 1000 px).
        var put = BotEngine.Frozen((1000, 1000, -10, -32), 3000, 1000, -10, -32, 1000);
        Assert.NotNull(put);
        Assert.InRange(put!.Value.X, 18, 22);
        Assert.Equal(-32, put.Value.Y);
        // Both moved alike: nothing put right.
        Assert.Null(BotEngine.Frozen((1000, 1000, -10, -32), 3000, 1000, 20, -32, 1000));
        // Too little walked to tell (the arrow's own wobble): nothing put right.
        Assert.Null(BotEngine.Frozen((1000, 1000, -10, -32), 1600, 1000, -10, -32, 1000));
    }

    [Fact]
    public void The_little_map_place_put_right_keeps_following_from_there()
    {
        var tracker = new MinimapTracker();
        Assert.False(tracker.Known);
        tracker.MoveTo(40, -12);
        Assert.True(tracker.Known);
        Assert.Equal((40, -12), (tracker.X, tracker.Y));
    }
}
