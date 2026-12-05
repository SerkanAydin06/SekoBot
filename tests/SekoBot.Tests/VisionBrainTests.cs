using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>Farming from the picture alone: what the bot does by what the screen shows.</summary>
public class VisionBrainTests
{
    private const int W = 1558, H = 1000;
    private static readonly BotProfile Profile = new() { SkillEverySec = [0, 0, 0, 0, 0], PullGroups = false };

    /// <summary>Started 10 s ago, the camera set since (its keys held at the start).</summary>
    private static VisionBrain Started(BotProfile? p = null)
    {
        var brain = new VisionBrain(() => p ?? Profile);
        brain.Start(TimeSpan.FromSeconds(-10));
        brain.Tick(View(-10));
        brain.Tick(View(-5));
        return brain;
    }

    [Fact]
    public void Before_farming_the_camera_is_set_with_G_then_F()
    {
        var brain = new VisionBrain(() => Profile);
        brain.Start(TimeSpan.Zero);
        var first = brain.Tick(View(0, mobs: [Mob(800, 540)]));
        var holds = first.OfType<KeyHoldAction>().Select(h => h.Key).ToList();
        Assert.Equal([Profile.Keys.CameraTop, Profile.Keys.ZoomOut], holds);
        Assert.False(Down(first, Profile.Keys.Attack));
        // Nothing else while the keys are held.
        Assert.Empty(brain.Tick(View(1, mobs: [Mob(800, 540)])));
    }

    private static VisionView View(double t, double? hp = 1, double? mp = 1, double target = 0,
        ScreenMob[]? mobs = null, ScreenItem[]? items = null, double? slide = null, bool full = false,
        DeathWindow death = DeathWindow.None, Point? popup = null) =>
        new(new GameState(TimeSpan.FromSeconds(t), W, H, hp, mp, target, 0), mobs ?? [], items ?? [], slide, full, death, popup);

    [Fact]
    public void Dead_it_waits_for_the_button_clicks_it_then_waits_for_full_hp()
    {
        var brain = Started();
        // The button not clickable yet: no click, nothing else.
        var waiting = new List<BotAction>();
        for (double t = 1; t < 6; t += 0.5)
            waiting.AddRange(brain.Tick(View(t, mobs: [Mob(800, 540)], death: DeathWindow.Waiting)));
        Assert.DoesNotContain(waiting, a => a is ClickAction);
        Assert.False(Down(waiting, Profile.Keys.Attack));
        Assert.Equal(1, brain.Deaths);
        // Clickable: "Burada yeniden başla" clicked (once in 3 s).
        var ready = brain.Tick(View(6, death: DeathWindow.Ready));
        Assert.Contains(ready, a => a is ClickAction c && c.Client == ScreenDeath.HereButton(W, H));
        Assert.DoesNotContain(brain.Tick(View(7, death: DeathWindow.Ready)), a => a is ClickAction);
        // Up again, HP low: no farming till it is full.
        Assert.False(Down(brain.Tick(View(8, hp: 0.5, mobs: [Mob(800, 540)])), Profile.Keys.Attack));
        Assert.Equal(BotPhase.Recovering, brain.Phase);
        Assert.True(Down(brain.Tick(View(30, hp: 1, mobs: [Mob(800, 540)])), Profile.Keys.Attack));
        Assert.Equal(1, brain.Deaths);
    }

    [Fact]
    public void With_the_bag_full_items_are_not_gone_for()
    {
        var brain = Started();
        var actions = new List<BotAction>();
        for (double t = 1; t < 5; t += 0.5)
            actions.AddRange(brain.Tick(View(t, items: [Item(1000, 505), Item(790, 505)], full: true)));
        Assert.False(Down(actions, Profile.Keys.MoveRight));
        Assert.DoesNotContain(actions, a => a is KeyTapAction { Key: var k } && k == Profile.Keys.Pickup);
    }

    private static ScreenMob Mob(int x, int y) => new(new Rectangle(x - 40, y - 40, 80, 12), new Point(x, y));

    private static ScreenItem Item(int x, int y, bool owned = false) => new(new Rectangle(x - 30, y - 8, 60, 16), owned);

    [Fact]
    public void Low_bars_drink_potions_not_too_often()
    {
        var brain = Started();
        var first = brain.Tick(View(1, hp: 0.3, mp: 0.1));
        Assert.Contains(first, a => a is KeyTapAction { Key: var k } && k == Profile.Keys.HpPotion);
        Assert.Contains(first, a => a is KeyTapAction { Key: var k } && k == Profile.Keys.MpPotion);
        Assert.DoesNotContain(brain.Tick(View(1.2, hp: 0.3, mp: 0.1)), a => a is KeyTapAction);
    }

    private static bool Down(IEnumerable<BotAction> actions, Keys key) => actions.Any(a => a is KeyDownAction d && d.Key == key);
    private static bool Up(IEnumerable<BotAction> actions, Keys key) => actions.Any(a => a is KeyUpAction u && u.Key == key);

    [Fact]
    public void The_nearest_mob_is_walked_to_with_the_keys_then_hit()
    {
        var brain = Started();
        // Up and right of the character (the middle): forward and right held, no mouse.
        var walk = brain.Tick(View(1, mobs: [Mob(1100, 300), Mob(200, 900)]));
        Assert.True(Down(walk, Profile.Keys.MoveForward) && Down(walk, Profile.Keys.MoveRight));
        Assert.False(Down(walk, Profile.Keys.Attack));
        Assert.DoesNotContain(walk, a => a is FindTargetAction or ClickAction);
        // Next to it: the keys let go, the attack key held.
        var hit = brain.Tick(View(2, mobs: [Mob(800, 540), Mob(200, 900)]));
        Assert.True(Up(hit, Profile.Keys.MoveForward) && Up(hit, Profile.Keys.MoveRight));
        Assert.True(Down(hit, Profile.Keys.Attack));
        // Its bar shows, then goes: killed, the pickup key pressed.
        brain.Tick(View(3, target: 1, mobs: [Mob(800, 540)]));
        Assert.Equal(BotPhase.Fighting, brain.Phase);
        var after = brain.Tick(View(6, target: 0));
        Assert.True(Up(after, Profile.Keys.Attack));
        Assert.Contains(after, a => a is KeyTapAction { Key: var k } && k == Profile.Keys.Pickup);
        Assert.Equal(1, brain.Kills);
    }

    [Fact]
    public void Next_to_a_mob_with_no_bar_it_is_hit_never_clicked_then_left()
    {
        var brain = Started();
        var actions = new List<BotAction>();
        for (double t = 1; t < 12; t += 0.5)
            actions.AddRange(brain.Tick(View(t, mobs: [Mob(800, 540)])));
        Assert.DoesNotContain(actions, a => a is FindTargetAction or ClickAction);
        Assert.True(Down(actions, Profile.Keys.Attack) && Up(actions, Profile.Keys.Attack));
    }

    [Fact]
    public void With_a_target_bar_a_far_mob_is_walked_to_without_attacking()
    {
        var brain = Started();
        var walk = brain.Tick(View(1, target: 0.9, mobs: [Mob(1200, 250)]));
        Assert.True(Down(walk, Profile.Keys.MoveForward) && Down(walk, Profile.Keys.MoveRight));
        Assert.False(Down(walk, Profile.Keys.Attack));
        // A bar and no mob in sight: no attack either.
        var brain2 = Started();
        Assert.False(Down(brain2.Tick(View(1, target: 0.9)), Profile.Keys.Attack));
        // Next to it: hit.
        Assert.True(Down(brain.Tick(View(2, target: 0.9, mobs: [Mob(800, 540)])), Profile.Keys.Attack));
    }

    [Fact]
    public void A_mob_hit_with_no_bar_whose_name_is_gone_is_killed()
    {
        var brain = Started();
        brain.Tick(View(1, mobs: [Mob(800, 540)]));
        brain.Tick(View(1.5));
        Assert.Equal(0, brain.Kills);
        brain.Tick(View(2.6));
        Assert.Equal(1, brain.Kills);
    }

    [Fact]
    public void Walking_to_a_mob_with_the_ground_still_is_stuck()
    {
        var brain = Started();
        var actions = new List<BotAction>();
        for (double t = 1; t < 7; t += 0.5)
            actions.AddRange(brain.Tick(View(t, mobs: [Mob(1300, 200)], slide: 0)));
        Assert.Contains(actions, a => a is NoteAction n && n.Text.Contains("Takıldı"));
    }

    [Fact]
    public void An_empty_hp_bar_is_death_the_window_waited_for()
    {
        var brain = Started();
        brain.Tick(View(1, hp: 0));
        // Dead (no window yet, as the game shows it ~15 s later): nothing done, not stopped.
        var waiting = brain.Tick(View(3.5, hp: 0, mobs: [Mob(800, 540)]));
        Assert.DoesNotContain(waiting, a => a is StopAction);
        Assert.False(Down(waiting, Profile.Keys.Attack));
        Assert.Equal(BotPhase.Dead, brain.Phase);
        Assert.Equal(1, brain.Deaths);
        // The window: clicked; up again: the HP waited for.
        Assert.Contains(brain.Tick(View(18, hp: 0, death: DeathWindow.Ready)), a => a is ClickAction);
        brain.Tick(View(20, hp: 0.3));
        Assert.Equal(BotPhase.Recovering, brain.Phase);
        Assert.Equal(1, brain.Deaths);
        // No window for minutes: stopped.
        var other = Started();
        other.Tick(View(1, hp: 0));
        Assert.Contains(other.Tick(View(1 + 121, hp: 0)), a => a is StopAction);
    }

    [Fact]
    public void Back_up_hp_potions_till_full_then_the_buffs_then_farming()
    {
        var p = new BotProfile { SkillEverySec = [60, 0, 90, 0, 0] };
        var brain = Started(p);
        brain.Tick(View(1, death: DeathWindow.Ready));
        // Up with little HP: an HP potion at once (over the set limit too), no attack.
        var up = brain.Tick(View(2, hp: 0.9, mobs: [Mob(800, 540)]));
        Assert.Equal(BotPhase.Recovering, brain.Phase);
        Assert.Contains(up, a => a is KeyTapAction { Key: var k } && k == p.Keys.HpPotion);
        Assert.False(Down(up, p.Keys.Attack));
        // Full: the two buffs one after the other, still no attack; then farming.
        var actions = new List<BotAction>();
        for (double t = 6; t < 9; t += 0.5)
            actions.AddRange(brain.Tick(View(t, hp: 1, mobs: [Mob(800, 540)])));
        var taps = actions.OfType<KeyTapAction>().Select(a => a.Key).ToList();
        Assert.Equal([p.Keys.Skills[0], p.Keys.Skills[2]], taps);
        Assert.False(Down(actions, p.Keys.Attack));
        Assert.True(Down(brain.Tick(View(10, hp: 1, mobs: [Mob(800, 540)])), p.Keys.Attack));
        // Their timers start again from then: not pressed again soon.
        Assert.DoesNotContain(brain.Tick(View(11, hp: 1, mobs: [Mob(800, 540)])), a => a is KeyTapAction { Key: var s } && s == p.Keys.Skills[0]);
    }

    [Fact]
    public void Hit_while_the_hp_fills_the_mob_is_fought_back()
    {
        var brain = Started();
        brain.Tick(View(1, death: DeathWindow.Ready));
        Assert.False(Down(brain.Tick(View(2, hp: 0.6, mobs: [Mob(800, 540)])), Profile.Keys.Attack));
        // The HP goes down: hit; the mob next to it hit back, the potions on.
        var hit = brain.Tick(View(3.6, hp: 0.5, mobs: [Mob(800, 540)]));
        Assert.True(Down(hit, Profile.Keys.Attack));
        Assert.Contains(hit, a => a is KeyTapAction { Key: var k } && k == Profile.Keys.HpPotion);
        // Not hit any more: waited again till full.
        brain.Tick(View(4.5, hp: 0.6, mobs: []));
        brain.Tick(View(7, hp: 0.7, mobs: []));
        var calm = brain.Tick(View(9, hp: 0.8, mobs: [Mob(800, 540)]));
        Assert.False(Down(calm, Profile.Keys.Attack));
        Assert.Equal(BotPhase.Recovering, brain.Phase);
    }

    [Fact]
    public void A_window_over_the_play_is_closed_by_its_x_only()
    {
        var brain = Started();
        var close = new Point(988, 225);
        var first = brain.Tick(View(1, mobs: [Mob(800, 540)], popup: close));
        Assert.Equal([close], first.OfType<ClickAction>().Select(c => c.Client));
        Assert.False(Down(first, Profile.Keys.Attack));
        Assert.Empty(brain.Tick(View(2, popup: close)).OfType<ClickAction>());
        Assert.Single(brain.Tick(View(4.1, popup: close)).OfType<ClickAction>());
    }

    [Fact]
    public void One_hit_of_an_empty_bar_is_no_death()
    {
        var brain = Started();
        brain.Tick(View(1, hp: 0));
        brain.Tick(View(1.5, hp: 0.4));
        Assert.DoesNotContain(brain.Tick(View(4, hp: 0)), a => a is StopAction);
    }

    private static int Pickups(IEnumerable<BotAction> actions) =>
        actions.Count(a => a is KeyTapAction { Key: var k } && k == Profile.Keys.Pickup);

    [Fact]
    public void An_owned_item_still_lying_after_two_presses_is_left()
    {
        var brain = Started();
        var item = Item(779, 556, owned: true);
        var actions = new List<BotAction>();
        for (double t = 1; t < 8; t += 0.5)
            actions.AddRange(brain.Tick(View(t, items: [item])));
        Assert.Equal(2, Pickups(actions));
        Assert.DoesNotContain(actions, a => a is ClickAction);
        Assert.Contains(actions, a => a is NoteAction n && n.Text.Contains("Sahipli"));
    }

    [Fact]
    public void An_item_is_walked_to_with_the_keys_and_taken_with_the_pickup_key()
    {
        var brain = Started();
        // To the right of the character: walked to, no mouse, no pickup yet.
        var walk = brain.Tick(View(1, items: [Item(1000, 505)]));
        Assert.True(Down(walk, Profile.Keys.MoveRight));
        Assert.DoesNotContain(walk, a => a is ClickAction);
        Assert.Equal(0, Pickups(walk));
        // Right under the character (the item over its name): the keys let go, the pickup key pressed.
        var actions = new List<BotAction>();
        for (double t = 1.5; t < 2.8; t += 0.5)
            actions.AddRange(brain.Tick(View(t, items: [Item(779, 556)])));
        Assert.True(Up(actions, Profile.Keys.MoveRight));
        Assert.InRange(Pickups(actions), 2, 3);
        // Not taken after a few presses: left (no long fine-tuning round it).
        var left = new List<BotAction>();
        for (double t = 3; t < 5; t += 0.5)
            left.AddRange(brain.Tick(View(t, items: [Item(779, 556)])));
        Assert.Contains(left, a => a is NoteAction n && n.Text.Contains("bırakıldı"));
        Assert.False(Down(left, Profile.Keys.MoveForward) || Down(left, Profile.Keys.MoveBack));
        // Gone right after a press: told taken.
        var near = Started();
        near.Tick(View(1, items: [Item(779, 556)]));
        Assert.Contains(near.Tick(View(1.5, items: [])), a => a is NoteAction n && n.Text.Contains("alındı"));
    }

    [Fact]
    public void An_item_a_little_off_is_walked_to_with_steady_keys()
    {
        var brain = Started();
        // 60 px right of where the character stands: the right key held (not pressed and let go again and again).
        var actions = new List<BotAction>();
        for (double t = 1; t < 2; t += 0.05)
            actions.AddRange(brain.Tick(View(t, items: [Item(839, 556)])));
        Assert.Equal(1, actions.Count(a => a is KeyDownAction { Key: var k } && k == Profile.Keys.MoveRight));
        Assert.DoesNotContain(actions, a => a is KeyUpAction);
    }

    [Fact]
    public void The_keys_are_not_turned_another_way_a_moment_after()
    {
        var brain = Started();
        // The item wavers left and right of the character on screen: the keys kept a moment, not flipped each look.
        var actions = new List<BotAction>();
        for (double t = 1; t < 1.5; t += 0.05)
            actions.AddRange(brain.Tick(View(t, items: [Item((int)(t * 20) % 2 == 0 ? 860 : 700, 556)])));
        Assert.True(actions.Count(a => a is KeyDownAction) <= 3);
    }

    [Fact]
    public void Far_items_are_not_gone_for()
    {
        var brain = Started();
        Assert.DoesNotContain(brain.Tick(View(1, items: [Item(100, 120)])), a => a is ClickAction);
    }

    [Fact]
    public void With_nothing_in_sight_it_looks_round()
    {
        var brain = Started();
        Assert.Contains(brain.Tick(View(1)), a => a is KeyHoldAction { Key: var k } && k == Profile.Keys.RotateCamera);
    }

    [Fact]
    public void Walking_to_the_target_with_the_ground_still_is_stuck()
    {
        var brain = Started();
        var actions = new List<BotAction>();
        for (double t = 1; t < 7; t += 0.5)
            actions.AddRange(brain.Tick(View(t, target: 0.8, mobs: [Mob(1300, 200)], slide: 0)));
        Assert.Contains(actions, a => a is NoteAction n && n.Text.Contains("Takıldı"));
        Assert.Contains(actions, a => a is KeyHoldAction { Key: var k } && k == Profile.Keys.MoveBack);
    }

    [Fact]
    public void Walking_to_the_target_is_not_stuck()
    {
        var brain = Started();
        var actions = new List<BotAction>();
        for (double t = 1; t < 7; t += 0.5)
            actions.AddRange(brain.Tick(View(t, target: 0.8, slide: 60)));
        Assert.DoesNotContain(actions, a => a is NoteAction n && n.Text.Contains("Takıldı"));
    }

    [Fact]
    public void Skills_are_pressed_by_their_timers()
    {
        var p = new BotProfile { SkillEverySec = [30, 0, 0, 0, 0] };
        var brain = Started(p);
        int presses = 0;
        for (double t = 0; t < 65; t += 0.5)
            presses += brain.Tick(View(t)).Count(a => a is KeyTapAction { Key: var k } && k == p.Keys.Skills[0]);
        Assert.Equal(2, presses); // -5 (when the camera was set), 25, 55 s
    }
}
