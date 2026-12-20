using System.Drawing;
using System.Windows.Forms;
using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Input;
using SekoBot.Memory;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The pickup key takes the first item of the game's own list within reach, not the closest (measured 2026-12-20).</summary>
public class PickOrderTests
{
    private static readonly Vec3 Me = new(0, 0, 0);
    private static GroundPick Item(long id, double x, double y, int order, bool junk = false) => new(id, new Vec3(x, y, 0), order, junk);

    [Fact]
    public void The_first_in_the_list_within_reach_is_taken()
    {
        // From the game: "*1:46/45°/86 1:49/-44°/45+ … 1:121/-111°/139": the one at 49 with the lower number.
        GroundPick[] items = [Item(1, 46, 0, 86), Item(2, 0, 49, 45), Item(3, 121, 0, 12)];
        Assert.Equal(2, Brain.Takes(items, Me, Brain.PickSure)?.Id);
        Assert.Equal(1, Brain.Takes(items, Me, Brain.PickSure, gone: 2)?.Id);
        Assert.Null(Brain.Takes([Item(3, 121, 0, 12)], Me, Brain.PickMost));
    }

    [Fact]
    public void Junk_matters_only_when_it_comes_earlier()
    {
        Assert.True(Brain.PickIsClean([Item(1, 40, 0, 5), Item(2, 10, 0, 9, junk: true)], Me));
        Assert.False(Brain.PickIsClean([Item(1, 10, 0, 9), Item(2, 60, 0, 5, junk: true)], Me));
        Assert.False(Brain.PickIsClean([Item(1, 10, 0, 9), Item(2, 90, 0, 5, junk: true)], Me)); // maybe in reach
        Assert.True(Brain.PickIsClean([Item(1, 10, 0, 9), Item(2, 110, 0, 5, junk: true)], Me));
    }

    [Fact]
    public void A_lone_item_is_pressed_for_again_at_once()
    {
        // 2026-12-20: the last yang of a heap needed a second press, held back 0.9 s each time ("Z 4 kez", 3.2 s).
        Assert.True(Brain.NoJunkLeft([Item(1, 60, 0, 5)], Me, gone: 1));
        Assert.True(Brain.NoJunkLeft([Item(1, 60, 0, 5), Item(2, 60, 0, 9)], Me, gone: 1));
        Assert.False(Brain.NoJunkLeft([Item(1, 60, 0, 5), Item(2, 60, 0, 9, junk: true)], Me, gone: 1));
    }

    [Fact]
    public void Stands_where_the_junk_is_out_of_reach()
    {
        var wanted = Item(1, 0, 0, 9);
        GroundPick[] items = [wanted, Item(2, 60, 0, 5, junk: true)];
        var spot = Assert.IsType<Vec3>(Brain.PickSpot(items, new Vec3(30, 0, 0), wanted));
        Assert.True(spot.X < 0);
        Assert.True(Brain.PickIsClean(items, spot));
        // Right on it: no such spot.
        Assert.Null(Brain.PickSpot([wanted, Item(2, 10, 0, 5, junk: true)], Me, wanted));
    }

    /// <summary>The character walks with the keys held; the key takes the first in the list within 85.</summary>
    private static (List<long> Taken, double Ms) Play(Vec3 me, List<GroundPick> items, long wanted)
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = true, PullGroups = false };
        var camera = new CameraView(new Vec3(0, 0, 1200), -80, 0, 0, 90);
        GameState? live = null;
        var brain = new Brain(() => p) { LatestState = () => live };
        brain.Start(TimeSpan.Zero);
        var held = new HashSet<Keys>();
        var taken = new List<long>();
        var going = new List<(double At, long Id)>();
        for (double t = 0; t < 8000; t += 33)
        {
            foreach (var g in going.Where(g => g.At <= t).ToList())
            {
                going.Remove(g);
                taken.Add(g.Id);
                items.RemoveAll(i => i.Id == g.Id);
            }
            var here = me;
            var drops = items.Where(i => !i.Junk).Select(i =>
            {
                var (r, u) = camera.ToScreenDirection(i.At.X - here.X, i.At.Y - here.Y);
                return new GroundSpot(i.Id, new Point((int)(960 + r * 0.75), (int)(540 - u * 0.75)), At: i.At, Name: "Yang");
            }).ToList();
            if (drops.Count == 0)
                return (taken, t);
            live = new GameState(TimeSpan.FromMilliseconds(t), 1920, 1080, 1, 1, 0, 1)
                { Drops = drops, Picks = [.. items], Walking = held.Count > 0, AttackPower = 189, Position = me, Camera = camera };
            foreach (var a in brain.Tick(live))
                if (a is KeyDownAction d)
                    held.Add(d.Key);
                else if (a is KeyUpAction u)
                    held.Remove(u.Key);
                else if (a is KeyTapAction { Key: Keys.Z } z && z.StillWanted?.Invoke() != false && Brain.Takes(items, me, 85, 0) is { } got)
                    going.Add((t + 400, going.Any(g => g.Id == got.Id) && Brain.Takes(items, me, 85, got.Id) is { } next ? next.Id : got.Id));
            double right = (held.Contains(Keys.D) ? 1 : 0) - (held.Contains(Keys.A) ? 1 : 0), up = (held.Contains(Keys.W) ? 1 : 0) - (held.Contains(Keys.S) ? 1 : 0);
            // The camera looks along +X: up the screen is +X, right is +Y.
            double len = Math.Sqrt(right * right + up * up);
            if (len > 0)
                me = me with { X = me.X + up / len * 15, Y = me.Y + right / len * 15 };
        }
        return (taken, 8000);
    }

    [Fact]
    public void Junk_beside_the_item_stays_on_the_ground()
    {
        for (int turn = 0; turn < 8; turn++)
        {
            double a = turn * Math.PI / 4;
            var from = new Vec3(Math.Cos(a) * 300, Math.Sin(a) * 300, 0);
            var early = Play(from, [Item(1, 0, 0, 9), Item(2, 60, 0, 5, junk: true)], 1);
            Assert.Equal([1L], early.Taken);
            var late = Play(from, [Item(1, 0, 0, 5), Item(2, 12, 0, 9, junk: true)], 1);
            Assert.Equal([1L], late.Taken);
        }
    }
}
