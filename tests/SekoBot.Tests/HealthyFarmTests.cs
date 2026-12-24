using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Memory;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

public class OthersMobsTests
{
    private static readonly Vec3 Me = new(20000, 18000, 900);
    private static WorldMob Mob(int id, double x, string after = "", bool us = false) =>
        new(id, 101, "Kaplan", 18, 500, 585, Me with { X = Me.X + x }, AttacksMe: us) { AfterPlayer = after };
    private static WorldSnapshot World(WorldMob[] mobs, params OtherPlayer[] players) => new(Me, null, mobs, players.Length, "c2", Players: players);
    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    [Fact]
    public void A_mob_after_another_player_and_those_asleep_beside_them_are_left()
    {
        var other = new OtherPlayer("Oyuncu", false, Me with { X = Me.X + 1500 });
        var look = new OthersMobs();
        var left = look.Look(World([Mob(1, 1400, "Oyuncu"), Mob(2, 1700), Mob(3, 4000), Mob(4, 200)], other), S(1), _ => false);
        Assert.Contains(1, left);
        Assert.Contains(2, left);
        Assert.DoesNotContain(3, left);
        Assert.DoesNotContain(4, left);
        // Gone a while: free again.
        Assert.Empty(look.Look(World([Mob(2, 1700)]), S(20), _ => false));
    }

    [Fact]
    public void A_player_only_passing_by_and_our_own_characters_take_nothing_away()
    {
        var other = new OtherPlayer("Oyuncu", false, Me with { X = Me.X + 1500 });
        Assert.Empty(new OthersMobs().Look(World([Mob(2, 1600)], other), S(1), _ => false));
        Assert.Empty(new OthersMobs().Look(World([Mob(1, 1400, "Oyuncu"), Mob(2, 1600)], other), S(1), n => n == "Oyuncu"));
    }

    [Fact]
    public void One_left_to_another_is_no_target_unless_it_is_after_us()
    {
        var camera = new CameraView(Me with { Z = Me.Z + 1000 }, -90, 0, 0, 90);
        var world = new WorldSnapshot(Me, camera, [Mob(1, 200), Mob(2, 100, us: true), Mob(3, 150)], 0, "c2");
        var view = BotEngine.MemoryView(world, new BotProfile(), 1920, 1080, others: new HashSet<int> { 1, 2 })!.Value;
        Assert.Equal([2, 3], view.Targets.Select(t => t.Id).Order());
    }
}

public class TourTests
{
    private static readonly Vec3 Me = new(0, 0, 0);
    private static Vec3 At(double x, double y = 0) => new(x, y, 0);

    [Fact]
    public void The_round_starts_on_the_side_that_saves_coming_back()
    {
        // One 2 m to the left, three on the right from 2.2 m on: left first, or the way back is the whole way.
        Assert.Equal(0, Brain.TourStart(Me, [At(-200), At(220), At(500), At(800)]));
        // The next mobs on the left: the right one first, then on.
        Assert.Equal(1, Brain.TourStart(Me, [At(-200), At(220)], next: At(-1500)));
    }

    [Fact]
    public void Of_two_about_as_near_the_one_ahead_comes_first()
    {
        Assert.Equal(1, Brain.TourStart(Me, [At(-200), At(210)], heading: (1, 0)));
        Assert.Equal(0, Brain.TourStart(Me, [At(-60), At(400)], heading: (1, 0)));
    }
}

public class FastFallTests
{
    private const int W = 1920, H = 1080;
    private static bool Flees(double from, double perSecond, int mobs)
    {
        var p = new BotProfile { LeashMeters = 0, NavigateMode = true };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        var me = new Vec3(20000, 18000, 900);
        var camera = new CameraView(me with { Z = 2000 }, -90, 0, 0, 90);
        for (int ms = 0; ms < 4000; ms += 100)
        {
            double hp = Math.Max(0.05, from - perSecond * ms / 1000);
            if (hp < 0.32)
                return false; // the old rule's turn
            var targets = Enumerable.Range(1, mobs).Select(i => new TargetInfo(i, new Point(W / 2 + 30, H / 2 + i), 90, 130, 103, 500, 500, 56, true, true) { Position = me with { X = me.X + 90, Y = me.Y + i } }).ToList();
            var said = brain.Tick(new GameState(TimeSpan.FromMilliseconds(ms), W, H, hp, 1, 0, 1)
            { Targets = targets, Position = me, Camera = camera, MobCandidates = [.. targets.Select(t => t.Spot)], Attackers = [.. targets.Select(t => t.Spot)] });
            if (said.OfType<NoteAction>().Any(n => n.Text.Contains("Tehlike")))
                return true;
        }
        return false;
    }

    [Fact]
    public void Falling_fast_among_many_we_get_away_before_it_is_too_late()
    {
        Assert.True(Flees(0.75, 0.13, 10));
        Assert.False(Flees(0.75, 0.05, 10)); // slowly: fought on
        Assert.False(Flees(0.75, 0.13, 3));  // three only: the usual limit
    }
}

public class WalkOnPickTests
{
    private const int W = 1920, H = 1080;
    private static readonly Vec3 Me = new(20000, 18000, 900);
    private static readonly BotProfile P = new() { LeashMeters = 0, NavigateMode = true, PickUpDrops = true, LootEveryMs = 0 };

    private static GameState Look(int ms, Vec3 me, Vec3? item, Vec3? junk = null)
    {
        var camera = new CameraView(me with { Z = 2000 }, -90, 0, 0, 90);
        Point Spot(Vec3 at) => camera.ToScreen(at, W, H) is { } f ? Point.Round(f) : new(0, 0);
        List<GroundPick> picks = [];
        if (junk is Vec3 j)
            picks.Add(new GroundPick(9, j, 0, true));
        if (item is Vec3 i)
            picks.Add(new GroundPick(1, i, 1, false));
        return new GameState(TimeSpan.FromMilliseconds(ms), W, H, 1, 1, 0, 1)
        {
            Position = me, Camera = camera, Drops = item is Vec3 at ? [new GroundSpot(1, Spot(at), At: at, Name: "Yang")] : [], Picks = picks,
        };
    }

    private const int Warm = 20_000;

    private static void Hold(HashSet<System.Windows.Forms.Keys> held, BotAction a)
    {
        if (a is KeyDownAction d) held.Add(d.Key);
        if (a is KeyUpAction u) held.Remove(u.Key);
    }

    /// <summary>Started, the camera set, nothing on the ground yet.</summary>
    private static Brain Ready(HashSet<System.Windows.Forms.Keys> held)
    {
        var brain = new Brain(() => P);
        brain.Start(TimeSpan.Zero);
        for (int ms = 0; ms < Warm; ms += 100)
            foreach (var a in brain.Tick(Look(ms, Me, null)))
                Hold(held, a);
        return brain;
    }

    /// <summary>Whether a move key is held, and how often the pickup key went out, after each look.</summary>
    private static List<(bool Walks, int Presses)> Run(Vec3 item, Vec3? junk, int until)
    {
        var held = new HashSet<System.Windows.Forms.Keys>();
        var seen = new List<(bool, int)>();
        System.Windows.Forms.Keys[] moves = [P.Keys.MoveForward, P.Keys.MoveBack, P.Keys.MoveLeft, P.Keys.MoveRight];
        var brain = Ready(held);
        for (int ms = 0; ms < until; ms += 100)
        {
            int presses = 0;
            foreach (var a in brain.Tick(Look(Warm + ms, Me, item, junk)))
            {
                Hold(held, a);
                if (a is KeyTapAction k && k.Key == P.Keys.Pickup) presses++;
            }
            seen.Add((held.Overlaps(moves), presses));
        }
        return seen;
    }

    [Fact]
    public void The_first_press_goes_out_walking_on_and_then_it_is_stood_for()
    {
        var seen = Run(Me with { X = Me.X + 70 }, null, 1000);
        int first = seen.FindIndex(s => s.Presses > 0), second = seen.FindIndex(first + 1, s => s.Presses > 0);
        Assert.True(first >= 0 && second > first);
        Assert.True(seen[first].Walks);
        Assert.False(seen[second].Walks);
    }

    [Fact]
    public void With_junk_by_the_item_the_place_is_kept()
    {
        // Clean where we stand; right on the item the junk, earlier in the list, would be taken.
        var seen = Run(Me with { X = Me.X + 50 }, Me with { X = Me.X + 130 }, 300);
        var press = seen.First(s => s.Presses > 0);
        Assert.False(press.Walks);
    }

    [Fact]
    public void Time_spent_on_something_else_is_no_failing_to_get_to_an_item()
    {
        var brain = Ready([]);
        var item = Me with { X = Me.X + 490 };
        bool Left(int ms) => brain.Tick(Look(Warm + ms, Me, item)).OfType<NoteAction>().Any(n => n.Text.Contains("takıldı") || n.Text.Contains("ulaşılamadı"));
        Assert.False(Left(0));
        Assert.False(Left(100));
        Assert.False(Left(3600)); // a skill in between
        bool given = false;
        for (int ms = 3700; ms < 7500; ms += 100)
            given |= Left(ms);
        Assert.True(given); // really not getting nearer: left as before
    }
}

public class IdlePotionTests
{
    private static readonly Vec3 Me = new(20000, 18000, 900);
    private static readonly GroundItem Potion = new(1, Me, 27002);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_potion_left_lying_is_neither_wanted_nor_junk_and_none_is_thrown(bool bySwitch)
    {
        var p = new BotProfile { PickUpDrops = true, LootYang = true };
        var world = new WorldSnapshot(Me, null, [], 0, "c2") { Drops = [Potion] };
        Assert.True(BotEngine.WantedLoot(Potion, p));
        Assert.False(BotEngine.PicksNear(world, p, null)![0].Idle);
        if (bySwitch)
            p.LootPotions = false;
        else
            p.LootSkip = [27002];
        Assert.False(BotEngine.WantedLoot(Potion, p));
        Assert.False(BotEngine.IsJunk(Potion, world, p, null));
        Assert.True(BotEngine.PicksNear(world, p, null)![0].Idle);
        int slot = CharacterProgress.FirstBagSlot;
        Assert.False(BotEngine.ShouldThrow(new InventoryItem(slot, 27002, 200), p, new HashSet<(int, int)> { (slot, 27002) }));
        // Ticked "At" it is junk as before.
        p.LootThrow = [27002];
        Assert.True(BotEngine.IsJunk(Potion, world, p, null));
    }
}
