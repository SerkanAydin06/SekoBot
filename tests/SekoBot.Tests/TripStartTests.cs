using System.Drawing;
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

/// <summary>
/// The little map taking the town for the farm area (2026-12-13 22:50): the M map's place checked against the area's file,
/// far off → the little map was wrong, the area's file left as it was.
/// </summary>
public class AreaPlaceCheckTests
{
    private static readonly BotEngine.FarmPlace Kept = new("c2", 23593, 51441, 0, 0);

    [Fact]
    public void The_area_taken_in_the_town_far_from_its_place_on_the_M_map_is_wrong()
    {
        // The town, ~180 m from the area by the M map.
        Assert.True(BotEngine.PlaceWrong(Kept, "c2", 21449, 35683, new Point(0, 0)));
        // Another map altogether.
        Assert.True(BotEngine.PlaceWrong(Kept, "c3", 23593, 51441, new Point(0, 0)));
    }

    [Fact]
    public void The_area_where_its_file_says_or_with_nothing_to_check_by_is_right()
    {
        Assert.False(BotEngine.PlaceWrong(Kept, "c2", 23900, 51700, new Point(0, 0)));
        Assert.False(BotEngine.PlaceWrong(null, "c2", 21449, 35683, new Point(0, 0)));
        // Another area's middle on the little map (a new area there): not this file's.
        Assert.False(BotEngine.PlaceWrong(Kept, "c2", 21449, 35683, new Point(40, -12)));
    }

    [Fact]
    public void No_marks_are_kept_while_the_tracker_is_told_not_to()
    {
        var tracker = new MinimapTracker { Keeps = false };
        Assert.False(tracker.Keeps);
    }
}
