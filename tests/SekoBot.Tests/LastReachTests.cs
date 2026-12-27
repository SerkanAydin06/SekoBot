using System.Drawing;
using System.Windows.Forms;
using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Input;
using SekoBot.Memory;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>An item at the foot of a tree: the key tried from where it may just reach, and the trunk gone along (videos of 2026-12-26).</summary>
public class LastReachTests
{
    private const int W = 1920, H = 1080, Warm = 20_000;
    private static readonly Vec3 Start = new(20000, 18000, 900);
    private static readonly BotProfile P = new() { LeashMeters = 0, NavigateMode = true, PickUpDrops = true, LootEveryMs = 0 };

    /// <summary>Walks at 2 m/s in a small world with one round trunk; the key takes what lies within 88 units.</summary>
    private static (int? TakenAt, int Presses) Walk(Vec3 item, Vec3 trunk, double radius, bool special = false, Vec3? junk = null, Vec3? asleep = null)
    {
        var brain = new Brain(() => P);
        brain.Start(TimeSpan.Zero);
        var held = new HashSet<Keys>();
        var me = Start;
        int presses = 0;
        for (int ms = 0; ms < Warm + 12_000; ms += 50)
        {
            var camera = new CameraView(me with { Z = 2000 }, -90, 0, 0, 90);
            var spot = camera.ToScreen(item, W, H) is { } f ? Point.Round(f) : new Point(0, 0);
            List<GroundPick> picks = [];
            if (junk is Vec3 j)
                picks.Add(new GroundPick(9, j, 0, true));
            picks.Add(new GroundPick(1, item, 1, false));
            bool there = ms >= Warm;
            double x = (held.Contains(P.Keys.MoveRight) ? 1 : 0) - (held.Contains(P.Keys.MoveLeft) ? 1 : 0);
            double y = (held.Contains(P.Keys.MoveForward) ? 1 : 0) - (held.Contains(P.Keys.MoveBack) ? 1 : 0);
            foreach (var a in brain.Tick(new GameState(TimeSpan.FromMilliseconds(ms), W, H, 1, 1, 0, 1)
            {
                Position = me, Camera = camera, Walking = x != 0 || y != 0,
                Drops = there ? [new GroundSpot(1, spot, special, item, Name: "Yang")] : [], Picks = there ? picks : [],
                Bodies = there && asleep is Vec3 lies ? [new WorldBody(7, lies, 40, false, true)] : [],
            }))
            {
                if (a is KeyDownAction d) held.Add(d.Key);
                if (a is KeyUpAction u) held.Remove(u.Key);
                if (there && a is KeyTapAction t && t.Key == P.Keys.Pickup && (t.StillWanted?.Invoke() ?? true))
                {
                    presses++;
                    if (me.DistanceXY(item) <= 88)
                        return (ms - Warm, presses);
                }
            }
            if (!there || x == 0 && y == 0)
                continue;
            // Screen to world: turned back from what the camera shows.
            var (rx, ry) = camera.ToScreenDirection(1, 0);
            var (ux, uy) = camera.ToScreenDirection(0, 1);
            double wx = x * rx + y * ry, wy = x * ux + y * uy, l = Math.Sqrt(wx * wx + wy * wy);
            var next = me with { X = me.X + wx / l * 10, Y = me.Y + wy / l * 10 };
            // Into the trunk: slides along it.
            double away = next.DistanceXY(trunk);
            if (away < radius)
                next = next with { X = trunk.X + (next.X - trunk.X) / away * radius, Y = trunk.Y + (next.Y - trunk.Y) / away * radius };
            me = next;
        }
        return (null, presses);
    }

    [Fact]
    public void Held_up_just_beyond_the_sure_reach_the_key_is_tried()
    {
        var item = Start with { X = Start.X + 600 };
        Assert.NotNull(Walk(item, item, 83).TakenAt);
        Assert.NotNull(Walk(item, item, 83, special: true).TakenAt);
    }

    [Fact]
    public void An_item_on_the_other_side_of_the_trunk_is_come_round_to()
    {
        var item = Start with { X = Start.X + 600 };
        // Straight at it the trunk holds us 1.4 m off; along it there is a side to take it from.
        Assert.NotNull(Walk(item, item with { X = item.X - 40 }, 100, special: true).TakenAt);
    }

    [Fact]
    public void One_asleep_inside_the_rock_does_not_keep_us_from_going_round_to_an_important_item()
    {
        var item = Start with { X = Start.X + 600 };
        var rock = item with { X = item.X - 40 };
        Assert.NotNull(Walk(item, rock, 100, special: true, asleep: rock).TakenAt);
    }

    [Fact]
    public void Junk_in_reach_keeps_an_ordinary_item_from_being_pressed_for()
    {
        var item = Start with { X = Start.X + 600 };
        var junk = item with { X = item.X - 20 };
        Assert.Equal(0, Walk(item, item, 83, junk: junk).Presses);
        Assert.NotNull(Walk(item, item, 83, special: true, junk: junk).TakenAt);
    }

    [Fact]
    public void Straight_first_then_along_it_either_way()
    {
        Assert.Equal(0, Brain.LastReachWay(100, 5, TimeSpan.FromMilliseconds(Brain.LastReachMs)));
        Assert.Equal(2, Brain.LastReachWay(100, 5, TimeSpan.FromMilliseconds(Brain.LastReachMs + 1000)));
        Assert.Equal(6, Brain.LastReachWay(100, 5, TimeSpan.FromMilliseconds(Brain.LastReachMs + 3000)));
    }
}
