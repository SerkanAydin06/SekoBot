using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>Farming from the picture: the farm area by the little map, the skills by the skill bar, gathering groups.</summary>
public class VisionFarmTests
{
    private const int W = 1558, H = 1000;

    private static BotProfile Plain(double leash = 10, bool pull = false) =>
        new() { SkillEverySec = [0, 0, 0, 0, 0], PullGroups = pull, LeashMeters = leash, PullMaxMobs = 5 };

    private static VisionBrain Started(BotProfile p)
    {
        var brain = new VisionBrain(() => p);
        brain.Start(TimeSpan.FromSeconds(-10));
        brain.Tick(View(-10));
        brain.Tick(View(-5));
        return brain;
    }

    private static VisionView View(double t, double? hp = 1, double target = 0, ScreenMob[]? mobs = null,
        MapFix? map = null, ScreenSlot[]? skills = null, double? slide = null) =>
        new(new GameState(TimeSpan.FromSeconds(t), W, H, hp, 1, target, 0), mobs ?? [], [], slide, Map: map, Skills: skills);

    private static MapFix At(double t, int x, int y, params PointF[] mobs) => new(x, y, TimeSpan.FromSeconds(t), mobs);

    private static ScreenMob Mob(int x, int y) => new(new Rectangle(x - 40, y - 40, 80, 12), new Point(x, y));

    private static bool Down(IEnumerable<BotAction> actions, Keys key) => actions.Any(a => a is KeyDownAction d && d.Key == key);
    private static bool Up(IEnumerable<BotAction> actions, Keys key) => actions.Any(a => a is KeyUpAction u && u.Key == key);
    private static bool Note(IEnumerable<BotAction> actions, string part) => actions.Any(a => a is NoteAction n && n.Text.Contains(part));

    [Theory]
    // Forward walks north on the little map: back to the start (south) is the back key.
    [InlineData(0, -1, nameof(KeyBindings.MoveBack))]
    // The camera turned: forward walks east; the start (west) is behind: the back key too, by the learned way.
    [InlineData(1, 0, nameof(KeyBindings.MoveBack))]
    // Forward walks west; the start is east: back again.
    [InlineData(-1, 0, nameof(KeyBindings.MoveBack))]
    public void Out_of_the_area_it_learns_which_way_the_keys_walk_and_goes_back(int wx, int wy, string want)
    {
        var p = Plain(leash: 10); // 10 m: ~15 px of the little map
        var brain = Started(p);
        // Nothing on screen: walking somewhere in the area (forward first: which way the keys walk isn't known).
        var start = brain.Tick(View(1, map: At(1, 0, 0)));
        Assert.Equal(new Point(0, 0), brain.Home);
        Assert.True(Down(start, p.Keys.MoveForward));
        // Out of the area: still forward till the way is learned.
        var gone = brain.Tick(View(2, map: At(2, 20 * wx, 20 * wy)));
        Assert.True(brain.Returning);
        Assert.True(Note(gone, "Farm alanının dışına"));
        Assert.False(Up(gone, p.Keys.MoveForward));
        // The place moving the way forward walks: learned.
        var back = new List<BotAction>();
        back.AddRange(brain.Tick(View(2.5, map: At(2.5, 22 * wx, 22 * wy))));
        back.AddRange(brain.Tick(View(3, map: At(3, 24 * wx, 24 * wy))));
        back.AddRange(brain.Tick(View(3.5, map: At(3.5, 26 * wx, 26 * wy))));
        Assert.True(brain.HeadingKnown);
        var key = (Keys)typeof(KeyBindings).GetProperty(want)!.GetValue(p.Keys)!;
        Assert.True(Down(back, key));
        Assert.True(Up(back, p.Keys.MoveForward));
        Assert.Equal(BotPhase.Returning, brain.Phase);
        // Well inside again: farming on.
        var home = brain.Tick(View(6, map: At(6, 3 * wx, 3 * wy)));
        Assert.False(brain.Returning);
        Assert.True(Note(home, "Farm alanına dönüldü"));
    }

    [Fact]
    public void With_no_mob_on_screen_the_nearest_mob_on_the_little_map_is_walked_to()
    {
        var p = Plain(leash: 40);
        var brain = Started(p);
        // A mob dot east of the character; the way the keys walk not known: forward to learn it (north here).
        var dot = new PointF(30, 0);
        var first = brain.Tick(View(1, map: At(1, 0, 0, dot)));
        Assert.True(Note(first, "küçük haritadaki en yakın moba"));
        Assert.True(Down(first, p.Keys.MoveForward));
        var right = new List<BotAction>();
        right.AddRange(brain.Tick(View(1.4, map: At(1.4, 0, -2, new PointF(30, 2)))));
        right.AddRange(brain.Tick(View(1.8, map: At(1.8, 0, -4, new PointF(30, 4)))));
        right.AddRange(brain.Tick(View(2.2, map: At(2.2, 0, -6, new PointF(30, 6)))));
        Assert.True(brain.HeadingKnown);
        Assert.True(Down(right, p.Keys.MoveRight));
        Assert.Equal(BotPhase.Moving, brain.Phase);
        // Not the camera turned round to look for mobs.
        Assert.DoesNotContain(right, a => a is KeyHoldAction h && h.Key == p.Keys.RotateCamera);
    }

    [Fact]
    public void A_mob_dot_outside_the_area_is_not_walked_to()
    {
        var p = Plain(leash: 10);
        var brain = Started(p);
        var actions = brain.Tick(View(1, map: At(1, 0, 0, new PointF(60, 0))));
        Assert.False(Note(actions, "en yakın moba"));
    }

    private static ScreenSlot[] Slots(params (bool Filled, bool Ready, bool? Buffed)[] s) =>
        [.. s.Select(x => new ScreenSlot(x.Filled, x.Ready, x.Buffed)), .. Enumerable.Repeat(new ScreenSlot(false, false, null), 5 - s.Length)];

    [Fact]
    public void A_buff_is_pressed_only_when_its_picture_is_gone_from_the_top_left()
    {
        var p = Plain(leash: 0);
        var brain = Started(p);
        // F1 on (its picture at the top left): a buff, not pressed.
        var on = brain.Tick(View(1, skills: Slots((true, true, true))));
        Assert.Equal(VisionBrain.SkillKind.Buff, brain.KindOf(0));
        Assert.DoesNotContain(on, a => a is KeyTapAction { Key: var k } && k == p.Keys.Skills[0]);
        // Gone: pressed (once; its slot then dark).
        var off = brain.Tick(View(5, skills: Slots((true, true, false))));
        Assert.Contains(off, a => a is KeyTapAction { Key: var k } && k == p.Keys.Skills[0]);
        Assert.DoesNotContain(brain.Tick(View(5.5, skills: Slots((true, false, false)))), a => a is KeyTapAction);
        // An empty slot is never pressed.
        Assert.DoesNotContain(brain.Tick(View(9, skills: Slots((true, false, true), (false, false, null)))), a => a is KeyTapAction);
    }

    [Fact]
    public void An_unknown_skill_is_tried_once_and_learned_as_an_attack_then_used_only_while_hitting()
    {
        var p = Plain(leash: 0);
        var brain = Started(p);
        // F2 has a skill, not on at the top left: pressed once, calm, to see what it is.
        var tried = brain.Tick(View(1, skills: Slots((false, false, null), (true, true, false))));
        Assert.Contains(tried, a => a is KeyTapAction { Key: var k } && k == p.Keys.Skills[1]);
        // Its slot went dark, no buff at the top left: an attack skill.
        brain.Tick(View(2, skills: Slots((false, false, null), (true, false, false))));
        var learned = brain.Tick(View(4, skills: Slots((false, false, null), (true, true, false))));
        Assert.Equal(VisionBrain.SkillKind.Attack, brain.KindOf(1));
        Assert.True(Note(learned, "saldırı skili"));
        // Not pressed with no fight.
        Assert.DoesNotContain(brain.Tick(View(6, skills: Slots((false, false, null), (true, true, false)))), a => a is KeyTapAction);
        // Hitting a mob (its bar showing, next to it): pressed.
        var ready = Slots((false, false, null), (true, true, false));
        brain.Tick(View(7, target: 0.9, mobs: [Mob(800, 540)], skills: ready));
        var fight = brain.Tick(View(7.5, target: 0.8, mobs: [Mob(800, 540)], skills: ready));
        Assert.Contains(fight, a => a is KeyTapAction { Key: var k } && k == p.Keys.Skills[1]);
    }

    [Fact]
    public void A_group_is_gathered_mob_by_mob_then_fought_together()
    {
        var p = Plain(leash: 0, pull: true);
        var brain = Started(p);
        // Three mobs round; the nearest walked to and hit a moment.
        var hit = brain.Tick(View(1, mobs: [Mob(800, 540), Mob(1100, 300), Mob(500, 750)]));
        Assert.True(Note(hit, "Mob toplanıyor"));
        Assert.Equal(VisionBrain.PullState.Pulling, brain.Pulling);
        hit.AddRange(brain.Tick(View(1.2, mobs: [Mob(800, 540), Mob(1100, 300), Mob(500, 750)])));
        Assert.True(Down(hit, p.Keys.Attack));
        // Hit long enough: on to the next (not the one next to the character, which follows).
        brain.Tick(View(2, target: 0.95, mobs: [Mob(800, 540), Mob(1100, 300), Mob(500, 750)]));
        var next = brain.Tick(View(2.2, target: 0.95, mobs: [Mob(790, 530), Mob(1100, 300), Mob(500, 750)]));
        Assert.True(Up(next, p.Keys.Attack));
        Assert.Equal(BotPhase.Gathering, brain.Phase);
        Assert.True(Down(next, p.Keys.MoveLeft) || Down(next, p.Keys.MoveRight));
        // Three round the character: gathered, all fought.
        var fight = brain.Tick(View(4, target: 0.9, mobs: [Mob(790, 530), Mob(760, 560), Mob(820, 500)]));
        Assert.True(Note(fight, "Toplama bitti"));
        Assert.Equal(VisionBrain.PullState.Fighting, brain.Pulling);
        fight.AddRange(brain.Tick(View(4.2, target: 0.9, mobs: [Mob(790, 530), Mob(760, 560), Mob(820, 500)])));
        Assert.True(Down(fight, p.Keys.Attack));
        Assert.Equal(BotPhase.Fighting, brain.Phase);
    }

    [Fact]
    public void Gathering_stops_when_the_hp_drops()
    {
        var p = Plain(leash: 0, pull: true);
        var brain = Started(p);
        brain.Tick(View(1, mobs: [Mob(800, 540), Mob(1100, 300)]));
        var low = brain.Tick(View(1.5, hp: 0.5, mobs: [Mob(800, 540), Mob(1100, 300)]));
        Assert.True(Note(low, "can %50"));
        Assert.Equal(VisionBrain.PullState.Fighting, brain.Pulling);
    }

    [Fact]
    public void A_mob_too_strong_is_left_and_walked_away_from()
    {
        var p = Plain(leash: 0);
        var brain = Started(p);
        // Hitting a mob next to the character (up of it on screen): its HP hardly goes down, ours a lot.
        brain.Tick(View(1, hp: 1, target: 1, mobs: [Mob(780, 470)]));
        brain.Tick(View(2, hp: 0.85, target: 0.99, mobs: [Mob(780, 470)]));
        var away = brain.Tick(View(3, hp: 0.6, target: 0.98, mobs: [Mob(780, 470)]));
        Assert.True(Note(away, "çok güçlü"));
        Assert.True(brain.Fled);
        Assert.True(Up(away, p.Keys.Attack));
        // Away from it: down the screen (the back key).
        Assert.True(Down(away, p.Keys.MoveBack));
        // Not gone for again (not walked to, not hit) after the walk away.
        var after = new List<BotAction>();
        for (double t = 3.5; t < 15; t += 0.5)
            after.AddRange(brain.Tick(View(t, hp: 0.9, mobs: [Mob(780, 470)])));
        Assert.False(Down(after, p.Keys.Attack));
    }

    [Fact]
    public void After_dying_fewer_mobs_are_gathered_and_none_for_a_while()
    {
        var p = Plain(leash: 0, pull: true);
        var brain = Started(p);
        brain.Tick(View(1, mobs: [Mob(800, 540), Mob(1100, 300)]));
        Assert.Equal(VisionBrain.PullState.Pulling, brain.Pulling);
        brain.Tick(View(2, hp: 0, mobs: [Mob(800, 540)]));
        var dead = brain.Tick(View(4.5, hp: 0, mobs: [Mob(800, 540)]));
        Assert.True(Note(dead, "mob toplama 2 dakika yapılmayacak"));
        Assert.Equal(2, brain.PullWant);
        // Back up: no gathering for a while.
        brain.Tick(View(30, hp: 1, mobs: [Mob(1100, 300)]));
        brain.Tick(View(60, hp: 1, mobs: [Mob(1100, 300)]));
        Assert.NotEqual(VisionBrain.PullState.Pulling, brain.Pulling);
    }
}
