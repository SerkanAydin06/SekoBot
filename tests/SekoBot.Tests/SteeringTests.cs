using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Memory;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>Walking round mobs and players, and standing still for the mobs that come.</summary>
public class SteeringTests
{
    private const int Right = 0, Up = 6;
    private static SteerBody Mob(double x, double y) => new(x, y, 90, 220, 130);

    [Fact]
    public void Nobody_in_the_way_straight_on()
    {
        Assert.Equal(Up, Steering.Pick(0, -600, []));
        Assert.Equal(Up, Steering.Pick(0, -600, [Mob(0, 300), Mob(500, -300)]));   // behind, far aside
    }

    [Fact]
    public void Somebody_ahead_is_walked_round_not_into()
    {
        int way = Steering.Pick(0, -600, [Mob(-20, -300)]);
        Assert.Equal(Up + 1, way);                                                 // up and right: the free side
        Assert.Equal(Up - 1, Steering.Pick(0, -600, [Mob(20, -300)]));
    }

    [Theory]
    [InlineData(1), InlineData(2), InlineData(3), InlineData(4), InlineData(5), InlineData(6), InlineData(7), InlineData(8)]
    public void Never_walks_to_and_fro_through_a_crowd(int seed)
    {
        // Twelve standing about between us and a goal 12 m off (the old pushes turned back and forth here).
        var random = new Random(seed);
        var crowd = Enumerable.Range(0, 12).Select(_ => (X: random.NextDouble() * 900 - 450, Y: -150 - random.NextDouble() * 850)).ToList();
        double x = 0, y = 0;
        int held = -1, back = 0, ticks = 0;
        for (; ticks < 200 && Math.Sqrt(x * x + (y + 1200) * (y + 1200)) > 60; ticks++)
        {
            int way = Steering.Pick(-x, -1200 - y, [.. crowd.Select(c => Mob(c.X - x, c.Y - y))], held);
            if (held >= 0 && Steering.Apart(way, held) >= 3)
                back++;
            held = way;
            var (ux, uy) = Steering.Unit(way);
            x += ux * 30;
            y += uy * 30;
        }
        Assert.True(ticks < 90, $"{ticks} steps");      // 40 straight
        Assert.True(back <= 1, $"turned back {back} times");
    }

    [Fact]
    public void An_item_at_a_players_feet_is_come_to_from_the_free_side()
    {
        // The player between us and the item: 75 units past them.
        double x = 0, y = 0, nearest = double.MaxValue;
        int held = -1;
        for (int i = 0; i < 80 && Math.Sqrt(x * x + (y + 475) * (y + 475)) > 50; i++)
        {
            held = Steering.Pick(-x, -475 - y, [new SteerBody(-x, -400 - y, 90, 170, 90)], held);
            var (ux, uy) = Steering.Unit(held);
            x += ux * 25;
            y += uy * 25;
            nearest = Math.Min(nearest, Math.Sqrt(x * x + (y + 400) * (y + 400)));
        }
        Assert.True(Math.Sqrt(x * x + (y + 475) * (y + 475)) <= 50, "never got there");
        Assert.True(nearest >= 45, $"walked through the player ({nearest:0})");
    }

    [Fact]
    public void A_way_that_got_us_nowhere_is_not_taken_again_at_once()
    {
        Assert.True(Steering.Apart(Steering.Pick(0, -600, [], held: Up, blocked: Up), Up) >= 1);
    }

    [Fact]
    public void A_wall_beside_is_not_dodged_into()
    {
        Assert.Equal(Up - 1, Steering.Pick(0, -600, [Mob(-20, -300)], clear: (x, _) => x < 10));
    }

    // Yaw 0: world +X is up (W), world +Y is right (D).
    private static readonly Vec3 Me = new(20000, 18000, 900);

    private static GameState State(double ms, IReadOnlyList<TargetInfo> targets, params WorldBody[] bodies) =>
        new(TimeSpan.FromMilliseconds(ms), 1920, 1080, 1, 1, 0, 1)
        {
            Position = Me, Camera = new CameraView(Me with { Z = Me.Z + 1200 }, -82, 0, 0, 90), Walking = true, AttackPower = 200,
            Targets = targets, Bodies = bodies,
        };

    private static TargetInfo Chaser(int id, double away) =>
        new(id, new Point(960, 540 - (int)(away * 0.8)), away, 130, 100, 500, 500, 30, true, true, 0, Me with { X = Me.X + away });

    private static (Brain Brain, HashSet<Keys> Held) Run(BotProfile p, double until, Func<double, GameState> state)
    {
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        var held = new HashSet<Keys>();
        for (double t = 0; t < until; t += 100)
            foreach (var a in brain.Tick(state(t)))
            {
                if (a is KeyDownAction d) held.Add(d.Key);
                if (a is KeyUpAction u) held.Remove(u.Key);
            }
        return (brain, held);
    }

    [Fact]
    public void Mobs_running_at_us_are_waited_for_standing_still()
    {
        var p = new BotProfile { SkillEverySec = new int[5], PullGroups = false };
        var (_, held) = Run(p, 1500, t => State(t, [Chaser(1, 800 - t * 0.3)]));
        Assert.DoesNotContain(p.Keys.MoveForward, held);
        // One that doesn't come any nearer is walked to after all.
        (_, held) = Run(p, 2500, t => State(t, [Chaser(1, 600)]));
        Assert.Contains(p.Keys.MoveForward, held);
    }

    [Fact]
    public void A_player_in_the_way_is_walked_round()
    {
        var p = new BotProfile { SkillEverySec = new int[5], PullGroups = false };
        var mob = new TargetInfo(5, new Point(960, 60), 700, 130, 100, 500, 500, 30, false, false, 0, Me with { X = Me.X + 700 });
        var (_, held) = Run(p, 800, t => State(t, [mob], new WorldBody(5, mob.Position!.Value, 40, false, true),
            new WorldBody(-1, Me with { X = Me.X + 250, Y = Me.Y + 10 }, 40, true, false)));
        Assert.Contains(p.Keys.MoveForward, held);
        Assert.Contains(p.Keys.MoveLeft, held);
    }

    [Fact]
    public void An_ordinary_item_under_a_player_is_left_a_special_one_waited_for()
    {
        var p = new BotProfile { SkillEverySec = new int[5], PickUpDrops = true };
        foreach (bool special in new[] { false, true })
        {
            var item = new GroundSpot(7, new Point(960, 400), special, Me with { X = Me.X + 170 }, Name: "Yang");
            var (brain, held) = Run(p, 2500, t => State(t, [], new WorldBody(-1, Me with { X = Me.X + 110 }, 40, true, false)) with { Drops = [item], Walking = false });
            Assert.DoesNotContain(p.Keys.MoveForward, held);
            Assert.Equal(special, (brain.Doing ?? "").Contains("çekilmesi"));
        }
    }

    [Fact]
    public void A_mob_closing_the_way_to_a_special_item_is_killed_first()
    {
        var p = new BotProfile { SkillEverySec = new int[5], PickUpDrops = true, PullGroups = false };
        var item = new GroundSpot(7, new Point(960, 360), true, Me with { X = Me.X + 220 }, Name: "Çorap");
        TargetInfo wall = Chaser(1, 100), behind = new(2, new Point(960, 620), 100, 130, 100, 500, 500, 30, true, true, 0, Me with { X = Me.X - 100 });
        GameState At(double t, params TargetInfo[] mobs) =>
            State(t, mobs, [.. mobs.Select(m => new WorldBody(m.Id, m.Position!.Value, 40, false, false))]) with { Drops = [item], Walking = false };
        var (brain, held) = Run(p, 2500, t => At(t, wall, behind));
        Assert.Contains("önünü kapatan", brain.Doing ?? "");
        Assert.Contains(p.Keys.Attack, held);
        // Dead: on to the item, the attack let go of.
        (brain, held) = Run(p, 3200, t => t < 2500 ? At(t, wall, behind) : At(t, behind));
        Assert.DoesNotContain(p.Keys.Attack, held);
        Assert.Contains(p.Keys.MoveForward, held);
        // An ordinary item isn't fought for this way.
        item = item with { Special = false };
        (brain, _) = Run(p, 2500, t => At(t, wall, behind));
        Assert.DoesNotContain("önünü kapatan", brain.Doing ?? "");
    }
}
