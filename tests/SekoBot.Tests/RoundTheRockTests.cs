using System.Drawing;
using System.Windows.Forms;
using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Input;
using SekoBot.Memory;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>An important item on the far side of a rock is gone round to; one inside it is left at once (2026-12-27).</summary>
public class RoundTheRockTests
{
    private const int W = 1920, H = 1080, Warm = 20_000;
    private static readonly Vec3 Rock = new(20000, 18000, 900);
    private static readonly BotProfile P = new() { LeashMeters = 0, NavigateMode = true, PickUpDrops = true, LootEveryMs = 0 };

    /// <summary>Walks at 2 m/s; the key takes what lies within 88 units. <paramref name="free"/>: where the character may stand.</summary>
    private static (int? TakenAt, List<(int Ms, string Text)> Notes) Walk(Vec3 start, Vec3 item, Func<Vec3, Vec3> free, bool valuable = true, int most = 60_000)
    {
        var brain = new Brain(() => P);
        brain.Start(TimeSpan.Zero);
        var held = new HashSet<Keys>();
        var notes = new List<(int, string)>();
        var me = start;
        bool moving = false;
        for (int ms = 0; ms < Warm + most; ms += 50)
        {
            var camera = new CameraView(me with { Z = 2000 }, -90, 0, 0, 90);
            var spot = camera.ToScreen(item, W, H) is { } f ? Point.Round(f) : new Point(0, 0);
            bool there = ms >= Warm;
            foreach (var a in brain.Tick(new GameState(TimeSpan.FromMilliseconds(ms), W, H, 1, 1, 0, 1)
            {
                Position = me, Camera = camera, Walking = moving,
                Drops = there ? [new GroundSpot(1, spot, false, item, Name: "Balta", Valuable: valuable)] : [],
                Picks = there ? [new GroundPick(1, item, 1, false)] : [],
            }))
            {
                if (a is KeyDownAction d) held.Add(d.Key);
                if (a is KeyUpAction u) held.Remove(u.Key);
                if (a is NoteAction n && there) notes.Add((ms - Warm, n.Text));
                if (there && a is KeyTapAction t && t.Key == P.Keys.Pickup && (t.StillWanted?.Invoke() ?? true) && me.DistanceXY(item) <= 88)
                    return (ms - Warm, notes);
            }
            double x = (held.Contains(P.Keys.MoveRight) ? 1 : 0) - (held.Contains(P.Keys.MoveLeft) ? 1 : 0);
            double y = (held.Contains(P.Keys.MoveForward) ? 1 : 0) - (held.Contains(P.Keys.MoveBack) ? 1 : 0);
            moving = false;
            if (!there || x == 0 && y == 0)
                continue;
            var (rx, ry) = camera.ToScreenDirection(1, 0);
            var (ux, uy) = camera.ToScreenDirection(0, 1);
            double wx = x * rx + y * ry, wy = x * ux + y * uy, l = Math.Sqrt(wx * wx + wy * wy);
            var next = free(me with { X = me.X + wx / l * 10, Y = me.Y + wy / l * 10 });
            moving = next.DistanceXY(me) > 3;
            me = next;
        }
        return (null, notes);
    }

    private static Vec3 OutOfRock(Vec3 at)
    {
        const double radius = 220;
        double away = at.DistanceXY(Rock);
        return away >= radius ? at : at with { X = Rock.X + (at.X - Rock.X) / away * radius, Y = Rock.Y + (at.Y - Rock.Y) / away * radius };
    }

    private static Vec3 Around(double degrees, double away) =>
        Rock with { X = Rock.X + Math.Cos(degrees * Math.PI / 180) * away, Y = Rock.Y + Math.Sin(degrees * Math.PI / 180) * away };

    [Fact]
    public void An_important_item_on_the_far_side_of_a_rock_is_gone_round_to()
    {
        for (int side = 0; side < 360; side += 45)
            foreach (int from in new[] { 135, 180, 225 })
            {
                var (at, notes) = Walk(Around(side + from, 550), Around(side, 150), OutOfRock);
                Assert.True(at is < 20_000, $"{side}/{from}: {at} {string.Join(" | ", notes)}");
            }
    }

    [Fact]
    public void One_inside_the_rock_is_left_for_good_once_gone_round()
    {
        var (at, notes) = Walk(Around(0, 550), Around(120, 80), OutOfRock);
        Assert.Null(at);
        var note = Assert.Single(notes, n => n.Text.Contains("ulaş") || n.Text.Contains("takıldı"));
        Assert.Contains("içinde kalmış", note.Text);
        Assert.InRange(note.Ms, 0, 25_000);
    }

    [Fact]
    public void A_wall_with_no_way_round_is_tried_once_only()
    {
        // The character stays below the line, and between two more.
        static Vec3 Wall(Vec3 at) => at with { X = Math.Clamp(at.X, 19700, 20300), Y = Math.Min(at.Y, 18000) };
        var (at, notes) = Walk(new Vec3(20000, 17600, 900), new Vec3(20000, 18200, 900), Wall, most: 100_000);
        Assert.Null(at);
        var fails = notes.Where(n => n.Text.Contains("ulaş") || n.Text.Contains("takıldı")).ToList();
        Assert.Equal(Brain.SpecialDropTries, fails.Count);
        Assert.InRange(fails[^1].Ms, 0, 75_000);
    }
}
