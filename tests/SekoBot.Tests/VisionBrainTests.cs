using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>Farming from the picture alone: what the bot does by what the screen shows.</summary>
public class VisionBrainTests
{
    private const int W = 1558, H = 1000;
    private static readonly BotProfile Profile = new() { SkillEverySec = [0, 0, 0, 0, 0], PullGroups = false, VisionPickByClick = false };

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
    public void After_the_start_look_the_character_window_is_not_opened_again_at_once_for_the_exp()
    {
        // Seen (2026-12-09 21:51): C and I looked at, then C again three seconds later for the minute's EXP look.
        var brain = new VisionBrain(() => Profile) { LookAtStart = true, PeekExp = true };
        brain.Start(TimeSpan.Zero);
        var opens = new List<double>();
        for (double t = 0; t < 90; t += 0.25)
            if (brain.Tick(View(t)).OfType<KeyTapAction>().Any(k => k.Key == Profile.Keys.Character))
                opens.Add(t);
        // Taps two by two (opened, closed): each window's opening at least half a minute after the one before.
        var firsts = opens.Where((_, i) => i % 2 == 0).ToList();
        Assert.True(firsts.Count >= 2, string.Join(", ", opens));
        for (int i = 1; i < firsts.Count; i++)
            Assert.True(firsts[i] - firsts[i - 1] >= 30, string.Join(", ", opens));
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
        DeathWindow death = DeathWindow.None, Point? popup = null, int? hpNow = null, int? hpMost = null) =>
        new(new GameState(TimeSpan.FromSeconds(t), W, H, hp, mp, target, 0), mobs ?? [], items ?? [], slide, full, death, popup,
            HpNow: hpNow, HpMost: hpMost);

    /// <summary>Ticks every half second from <paramref name="from"/> to before <paramref name="to"/>: what was sent.</summary>
    private static List<BotAction> Run(VisionBrain brain, double from, double to, Func<double, VisionView> view)
    {
        var all = new List<BotAction>();
        for (double t = from; t < to; t += 0.5)
            all.AddRange(brain.Tick(view(t)));
        return all;
    }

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
        // While waiting the character window (C) and the inventory (I) not looked at (nothing changes there by dying).
        var looked = Run(brain, 8.5, 30, t => View(t, hp: t < 15 ? 0.5 : 1, mobs: [Mob(800, 540)]));
        Assert.DoesNotContain(looked, a => a is ShotAction);
        Assert.True(Down(looked, Profile.Keys.Attack));
        Assert.Equal(1, brain.Deaths);
    }

    [Fact]
    public void Dead_anywhere_it_never_comes_back_up_in_the_town()
    {
        // The user 2026-12-13: "hiç bi şekilde şehirde başlamayacak" (the town's spot is over the river from the roads,
        // the bot got stuck there). On the way among many mobs, and dead again a minute after coming back up: here.
        var brain = Started();
        brain.OnRoad = true;
        var crowd = Enumerable.Range(0, 10).Select(i => Mob(600 + 30 * i, 450 + 10 * i)).ToArray();
        var dying = Run(brain, 1, 7, t => View(t, mobs: crowd, death: t < 5 ? DeathWindow.Waiting : DeathWindow.Ready));
        Assert.Contains(dying, a => a is ClickAction c && c.Client == ScreenDeath.HereButton(W, H));
        Assert.DoesNotContain(dying, a => a is ClickAction c && c.Client == ScreenDeath.TownButton(W, H));
        Run(brain, 8, 60, t => View(t, hp: t < 15 ? 0.5 : 1));
        Assert.False(brain.TakeBackInTown());
        var again = Run(brain, 60, 68, t => View(t, death: t < 65 ? DeathWindow.Waiting : DeathWindow.Ready));
        Assert.DoesNotContain(again, a => a is ClickAction c && c.Client == ScreenDeath.TownButton(W, H));
        Assert.Contains(again, a => a is ClickAction c && c.Client == ScreenDeath.HereButton(W, H));
        Assert.Equal(2, brain.Deaths);
    }

    [Fact]
    public void Revived_on_a_trip_the_c_and_i_windows_are_not_opened_behind_the_open_m_map()
    {
        // 2026-12-09: dead on the way back, the M map open; the inventory opened behind it, not read, left open over
        // the little map (the place stood still, the farm area "moved along").
        var brain = Started();
        brain.StartTrip([new Point(0, -40), new Point(0, -80)], "farm alanına");
        for (double t = 1; t < 6; t += 0.5)
            brain.Tick(View(t, death: DeathWindow.Waiting));
        brain.Tick(View(6, death: DeathWindow.Ready));
        var up = Run(brain, 8, 20, t => View(t, hp: t < 15 ? 0.5 : 1));
        Assert.DoesNotContain(up, a => a is KeyTapAction { Key: var k } && (k == Profile.Keys.Inventory || k == Profile.Keys.Character));
        Assert.DoesNotContain(up, a => a is ShotAction);
    }

    [Fact]
    public void An_item_is_clicked_on_its_name_the_junk_by_it_no_matter_then_taken()
    {
        var p = new BotProfile { SkillEverySec = [0, 0, 0, 0, 0], PullGroups = false, VisionPickByClick = true };
        var brain = Started(p);
        var item = Item(900, 400);
        var junk = Item(905, 430) with { Skip = true, Name = "Kılıç+0" };
        var walking = Run(brain, 1, 2, t => View(t, items: [item, junk]));
        Assert.Contains(walking, a => a is ClickAction c && c.Client == item.Spot);
        Assert.DoesNotContain(walking, a => a is ClickAction c && c.Client == junk.Spot);
        Assert.False(Down(walking, p.Keys.MoveForward) || Down(walking, p.Keys.MoveBack) || Down(walking, p.Keys.MoveLeft) || Down(walking, p.Keys.MoveRight));
        // Gone: taken.
        var after = Run(brain, 2, 3, t => View(t, items: [junk]));
        Assert.Contains(after, a => a is NoteAction n && n.Text.Contains("tıklanarak alındı"));
    }

    [Fact]
    public void An_item_clicked_and_never_taken_is_left()
    {
        var p = new BotProfile { SkillEverySec = [0, 0, 0, 0, 0], PullGroups = false, VisionPickByClick = true };
        var brain = Started(p);
        var item = Item(900, 400);
        var all = Run(brain, 1, 16, t => View(t, items: [item]));
        Assert.InRange(all.Count(a => a is ClickAction), 2, 5);
        Assert.Contains(all, a => a is NoteAction n && n.Text.Contains("tıklandığı hâlde alınamadı"));
    }

    [Fact]
    public void Walking_to_an_item_no_skill_is_pressed_and_its_name_gone_a_moment_is_waited_for()
    {
        var p = new BotProfile { SkillEverySec = [5, 0, 0, 0, 0], PullGroups = false };
        var brain = Started(p);
        Run(brain, -4, 0, t => View(t)); // the skill pressed once before
        // An item far off (walked to a while): the skill due meanwhile is not pressed.
        var item = Item(1000, 400);
        brain.Tick(View(0, items: [item]));
        Assert.Equal(BotPhase.Looting, brain.Phase);
        var walking = Run(brain, 0.5, 8, t => View(t, items: [item]));
        Assert.DoesNotContain(walking, a => a is KeyTapAction { Key: var k } && k == p.Keys.Skills[0]);
        // Its name gone a moment, a mob in sight: not gone to.
        var lost = brain.Tick(View(8, mobs: [Mob(500, 300)]));
        Assert.False(Down(lost, p.Keys.Attack) || Down(lost, p.Keys.MoveLeft) || Down(lost, p.Keys.MoveForward));
        Assert.Equal(BotPhase.Looting, brain.Phase);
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
    public void A_mob_standing_in_the_way_is_gone_around_on_its_other_side()
    {
        // The user: "önünde mob doğuyor farketmiyor yürümeye çalışıyor hala eşyaya … yanından dolanması lazım".
        var brain = Started();
        var me = new Point(W / 2, (int)Math.Round(H * VisionBrain.StandsAt));
        var goal = new Point(me.X, me.Y - 250);
        var notes = new List<BotAction>();
        // Nothing in the way: straight on.
        Assert.Equal((0.0, -250.0), brain.AroundMobs(0, -250, View(1), goal, notes));
        // A mob a little right of the line, 80 px ahead: passed on the left, still going up.
        var (x, y) = brain.AroundMobs(0, -250, View(1.1, mobs: [Mob(me.X + 12, me.Y - 80)]), goal, notes);
        Assert.True(x < -100 && y < -100, $"{x}, {y}");
        Assert.Contains(notes, a => a is NoteAction { Text: var t } && t.Contains("yanından dolanılıyor"));
        // The mob walked to, one by the goal, one off to the side or behind: no one in the way.
        Assert.Equal((0.0, -250.0), brain.AroundMobs(0, -250, View(3, mobs: [Mob(goal.X + 5, goal.Y + 10)]), goal, notes));
        Assert.Equal((0.0, -250.0), brain.AroundMobs(0, -250, View(3.1, mobs: [Mob(me.X + 120, me.Y - 60), Mob(me.X, me.Y + 60)]), goal, notes));
    }

    [Fact]
    public void Low_bars_drink_potions_not_too_often()
    {
        var brain = Started();
        var first = brain.Tick(View(1, hp: 0.3, mp: 0.1));
        Assert.Contains(first, a => a is KeyTapAction { Key: var k } && k == Profile.Keys.HpPotion);
        Assert.Contains(first, a => a is KeyTapAction { Key: var k } && k == Profile.Keys.MpPotion);
        // The HP potion pressed twice (the game sometimes misses it), the second not counted as one more drunk.
        var hpTaps = first.OfType<KeyTapAction>().Where(t => t.Key == Profile.Keys.HpPotion).ToList();
        Assert.Equal(2, hpTaps.Count);
        Assert.Equal(1, hpTaps.Count(t => !t.Again));
        Assert.Single(first.OfType<KeyTapAction>(), t => t.Key == Profile.Keys.MpPotion);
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
        // Its bar shows, then goes: killed (no item near: the pickup key not pressed, no standing still).
        brain.Tick(View(3, target: 1, mobs: [Mob(800, 540)]));
        Assert.Equal(BotPhase.Fighting, brain.Phase);
        var after = brain.Tick(View(6, target: 0));
        Assert.True(Up(after, Profile.Keys.Attack));
        Assert.DoesNotContain(after, a => a is KeyTapAction { Key: var k } && k == Profile.Keys.Pickup);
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
        brain.Tick(View(0, death: DeathWindow.Ready));
        brain.Tick(View(1, death: DeathWindow.Ready));
        // Up with little HP: an HP potion at once (over the set limit too), no attack.
        var up = brain.Tick(View(2, hp: 0.9, mobs: [Mob(800, 540)]));
        Assert.Equal(BotPhase.Recovering, brain.Phase);
        Assert.Contains(up, a => a is KeyTapAction { Key: var k } && k == p.Keys.HpPotion);
        Assert.False(Down(up, p.Keys.Attack));
        // The windows looked at while it fills; full: the two buffs one after the other, still no attack; then farming.
        var actions = Run(brain, 2.5, 30, t => View(t, hp: t < 4 ? 0.9 : 1, mobs: [Mob(800, 540)]));
        int firstAttack = actions.FindIndex(a => a is KeyDownAction d && d.Key == p.Keys.Attack);
        Assert.True(firstAttack > 0);
        var before = actions.Take(firstAttack).OfType<KeyTapAction>().Select(a => a.Key).Where(k => p.Keys.Skills.Contains(k)).ToList();
        Assert.Equal([p.Keys.Skills[0], p.Keys.Skills[2]], before);
        // Their timers start again from then: not pressed again soon.
        Assert.DoesNotContain(actions.Skip(firstAttack), a => a is KeyTapAction { Key: var s } && s == p.Keys.Skills[0]);
    }

    [Fact]
    public void Hit_while_the_hp_fills_it_does_not_attack_and_drinks_on()
    {
        var brain = Started();
        brain.Tick(View(0, death: DeathWindow.Ready));
        brain.Tick(View(1, death: DeathWindow.Ready));
        Assert.False(Down(brain.Tick(View(2, hp: 0.6, mobs: [Mob(800, 540)])), Profile.Keys.Attack));
        // The HP goes down: hit; no attack (the user: "canı dolmadan saldırmasın"), the potions on.
        var hit = Run(brain, 2.5, 9, t => View(t, hp: 0.6 - (t - 2) * 0.03, mobs: [Mob(800, 540)]));
        Assert.False(Down(hit, Profile.Keys.Attack));
        Assert.True(hit.Count(a => a is KeyTapAction { Key: var k } && k == Profile.Keys.HpPotion) >= 4);
        Assert.Equal(BotPhase.Recovering, brain.Phase);
    }

    [Fact]
    public void Back_up_with_2_hp_it_is_alive_and_drinks()
    {
        var brain = Started();
        brain.Tick(View(0, death: DeathWindow.Ready));
        brain.Tick(View(1, death: DeathWindow.Ready));
        // "Burada yeniden başla" gives 2/1196: the bar looks empty, the number says alive (it was taken for dead).
        var up = Run(brain, 2, 6, t => View(t, hp: 2 / 1196.0, hpNow: 2, hpMost: 1196, mobs: [Mob(800, 540)]));
        Assert.Equal(BotPhase.Recovering, brain.Phase);
        Assert.Equal(1, brain.Deaths);
        Assert.True(up.Count(a => a is KeyTapAction { Key: var k } && k == Profile.Keys.HpPotion) >= 2);
        Assert.False(Down(up, Profile.Keys.Attack));
        // 0 over the bar: dead.
        Run(brain, 6, 9, t => View(t, hp: 0, hpNow: 0, hpMost: 1196));
        Assert.Equal(2, brain.Deaths);
    }

    [Fact]
    public void Back_up_at_the_farm_it_walks_away_from_the_mobs_while_the_hp_fills_then_farms_on()
    {
        // The user (2026-12-09): no standing still after dying, away from the danger while the potions fill the HP; the C
        // and I windows not looked at any more.
        var brain = Started();
        brain.Tick(View(0, death: DeathWindow.Ready));
        brain.Tick(View(1, death: DeathWindow.Ready));
        // A mob down right of the character: walked up left, the potions on, no attack.
        var filling = Run(brain, 2, 10, t => View(t, hp: 0.3, mobs: [Mob(850, 600)], slide: 3));
        Assert.True(Down(filling, Profile.Keys.MoveForward) && Down(filling, Profile.Keys.MoveLeft));
        Assert.False(Down(filling, Profile.Keys.MoveBack) || Down(filling, Profile.Keys.MoveRight));
        Assert.Contains(filling, a => a is NoteAction n && n.Text.Contains("moblardan uzaklaşılıyor"));
        Assert.Contains(filling, a => a is KeyTapAction { Key: var k } && k == Profile.Keys.HpPotion);
        Assert.False(Down(filling, Profile.Keys.Attack));
        Assert.DoesNotContain(filling, a => a is ShotAction);
        // Full: farming on, no C window asked.
        var on = Run(brain, 10, 20, t => View(t, hp: 1, mobs: [Mob(800, 540)]));
        Assert.DoesNotContain(on, a => a is ShotAction);
        Assert.True(Down(on, Profile.Keys.Attack));
    }

    [Fact]
    public void Back_up_and_read_full_at_once_it_still_walks_off_a_few_seconds_before_fighting()
    {
        // 2026-12-09 23:03: the HP read 96% the moment it was back up (the game gives next to none): it fought on at
        // once among 8 mobs and died again 7 s later.
        var brain = Started();
        brain.Tick(View(0, death: DeathWindow.Ready));
        brain.Tick(View(1, death: DeathWindow.Ready));
        var first = Run(brain, 2, 6.5, t => View(t, hp: 0.96, mobs: [Mob(850, 600), Mob(700, 560)], slide: 3));
        Assert.False(Down(first, Profile.Keys.Attack));
        Assert.Contains(first, a => a is NoteAction n && n.Text.Contains("moblardan uzaklaşılıyor"));
        // Read full a while after coming back: farming on.
        var on = Run(brain, 6.5, 15, t => View(t, hp: 1, mobs: [Mob(800, 540)]));
        Assert.True(Down(on, Profile.Keys.Attack));
    }

    [Fact]
    public void A_death_window_seen_one_moment_is_no_death()
    {
        var brain = Started();
        brain.Tick(View(1, mobs: [Mob(800, 540)], death: DeathWindow.Ready));
        var after = Run(brain, 1.5, 6, t => View(t, mobs: [Mob(800, 540)]));
        Assert.Equal(0, brain.Deaths);
        Assert.DoesNotContain(after, a => a is ClickAction c && c.Client == ScreenDeath.HereButton(W, H));
        Assert.True(Down(after, Profile.Keys.Attack));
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

    [Fact]
    public void An_important_item_is_gone_for_even_in_a_fight_far_on_the_screen()
    {
        var brain = Started();
        // Hitting a mob next to the character, its bar showing.
        brain.Tick(View(1, mobs: [Mob(800, 540)]));
        brain.Tick(View(1.5, target: 1, mobs: [Mob(800, 540)]));
        // A plain item far to the right: not gone for in the fight.
        var plain = brain.Tick(View(2, target: 0.9, mobs: [Mob(800, 540)], items: [Item(1400, 505)]));
        Assert.False(Down(plain, Profile.Keys.MoveRight));
        // The same item important (its name read): the attack let go, walked to, told.
        var important = Item(1400, 505) with { Name = "Azap Yelpazesi+2", Important = true };
        var go = brain.Tick(View(2.5, target: 0.8, mobs: [Mob(800, 540)], items: [important]));
        Assert.True(Up(go, Profile.Keys.Attack));
        Assert.True(Down(go, Profile.Keys.MoveRight));
        Assert.Contains(go, a => a is NoteAction n && n.Text.Contains("⭐") && n.Text.Contains("Azap Yelpazesi+2"));
        // The HP under the potion limit: the fight first.
        var low = Started();
        low.Tick(View(1, mobs: [Mob(800, 540)]));
        var hurt = low.Tick(View(1.5, hp: 0.2, target: 1, mobs: [Mob(800, 540)], items: [important]));
        Assert.False(Down(hurt, Profile.Keys.MoveRight));
    }

    [Fact]
    public void A_yang_with_junk_by_it_is_left_not_walked_to_nor_clicked()
    {
        // The user 2026-12-11: "çöp olan yangı bırakalım" (Z or a click took the junk with it).
        var p = new BotProfile { SkillEverySec = [0, 0, 0, 0, 0], PullGroups = false };
        var brain = Started(p);
        var yang = Item(840, 530) with { Name = "Yang" };
        var junk = Item(845, 555) with { Name = "Giyotin Pala+0", Skip = true };
        var seen = Run(brain, 1, 3, t => View(t, items: [yang, junk]));
        Assert.False(Down(seen, p.Keys.MoveRight));
        Assert.Equal(0, Pickups(seen));
        Assert.DoesNotContain(seen, a => a is ClickAction);
        Assert.Contains(seen, a => a is NoteAction n && n.Text.Contains("yang bırakıldı"));
        // Alone: gone for as before.
        var alone = Started(p);
        Assert.True(Down(Run(alone, 1, 2, t => View(t, items: [yang])), p.Keys.MoveRight));
    }

    [Fact]
    public void An_item_read_as_one_to_throw_is_left_lying_and_a_new_one_waits_for_its_name()
    {
        var brain = Started();
        // To the right: read as one that would be thrown: not walked to, nothing pressed.
        var junk = Item(1000, 505) with { Name = "Savaş Tırpanı+0", Skip = true };
        var left = Run(brain, 1, 3, t => View(t, items: [junk]));
        Assert.False(Down(left, Profile.Keys.MoveRight));
        Assert.Equal(0, Pickups(left));
        // A new one, its name being read: waited for; read as wanted: walked to.
        var unread = Item(1000, 505) with { Reading = true };
        Assert.False(Down(Run(brain, 3, 4, t => View(t, items: [unread])), Profile.Keys.MoveRight));
        Assert.True(Down(brain.Tick(View(4, items: [Item(1000, 505) with { Name = "Yay+0" }])), Profile.Keys.MoveRight));
    }

    [Fact]
    public void After_a_kill_the_pickup_key_is_not_pressed_blind_with_one_to_leave_near()
    {
        var brain = Started();
        brain.Tick(View(1, mobs: [Mob(800, 540)]));
        brain.Tick(View(1.5, target: 1, mobs: [Mob(800, 540)]));
        var junk = Item(779, 521) with { Name = "Savaş Tırpanı+0", Skip = true };
        var after = Run(brain, 3, 5, t => View(t, items: [junk]));
        Assert.Equal(0, Pickups(after));
    }

    [Fact]
    public void With_junk_by_the_wanted_item_it_stops_then_clicks_its_name()
    {
        // The character stands at (779, 540); an item lies 16 px over its label's middle. Yang near, junk right under it
        // (the user: "dip dibe olursa direk mouse ile doğru itemi tıklasa, ama hareketi bırakıp tıklaması lazım").
        var brain = Started();
        var yang = Item(779, 500) with { Name = "Kaynak Çan+0" };
        var junk = Item(779, 533) with { Name = "Giyotin Pala+0", Skip = true };
        var first = brain.Tick(View(1, items: [yang, junk]));
        Assert.DoesNotContain(first, a => a is ClickAction);
        Assert.False(Down(first, Profile.Keys.MoveForward));
        var then = Run(brain, 1.5, 2.5, t => View(t, items: [yang, junk]));
        Assert.Contains(then, a => a is ClickAction c && c.Client == yang.Spot);
        // The pointer then put off the ground (its box over the names by it otherwise).
        int clickAt = then.FindIndex(a => a is ClickAction);
        Assert.Contains(then.Skip(clickAt).OfType<HoverAction>(), hv => hv.Client.Y < H / 20);
        Assert.DoesNotContain(then, a => a is ClickAction c && c.Client == junk.Spot);
        Assert.False(Down(then, Profile.Keys.MoveForward));
        Assert.Equal(0, Pickups(first.Concat(then).ToList()));
    }

    [Fact]
    public void Walking_by_an_item_without_pressing_the_key_is_told_with_why()
    {
        // The user 2026-12-13: "3-4 kez üzerinden geçti, alamadı"; nothing in the log said so.
        var brain = Started();
        var seen = Run(brain, 1, 2, t => View(t, items: [Item(824, 521) with { Name = "Büyük Balta+0" }]));
        seen.AddRange(Run(brain, 2, 3, t => View(t, items: [Item(869, 521) with { Name = "Büyük Balta+0" }])));
        Assert.Contains(seen, a => a is NoteAction n && n.Text.Contains("yanından geçildi") && n.Text.Contains("Büyük Balta"));
    }

    [Fact]
    public void Piled_yangs_are_taken_with_the_key_not_clicked()
    {
        // The user 2026-12-12 evening: "üst üste yanglar var, mouse ile tıklayarak alıyor; ne gerek var, git topla"
        // (before: clicked, for a junk sword once hidden under such a pile, 02:21).
        var brain = Started();
        var yang = Item(779, 500) with { Name = "Yang" };
        var other = Item(781, 510) with { Name = "Yang" };
        var seen = Run(brain, 1, 3, t => View(t, items: [yang, other]));
        Assert.DoesNotContain(seen, a => a is ClickAction);
        Assert.True(Pickups(seen) > 0);
    }

    [Fact]
    public void An_item_to_sell_with_another_name_lying_over_it_is_still_clicked()
    {
        var brain = Started();
        var axe = Item(779, 500) with { Name = "Büyük Balta+0" };
        var other = Item(781, 510) with { Name = "Yang" };
        var seen = Run(brain, 1, 3, t => View(t, items: [axe, other]));
        Assert.Contains(seen, a => a is ClickAction);
    }

    [Fact]
    public void Junk_lying_a_bow_length_under_the_yang_makes_it_clicked_not_pressed_for()
    {
        // Seen 2026-12-10 20:12: a bow 52 px under the yang stood on; the key took the bow first.
        var brain = Started();
        var yang = Item(779, 500) with { Name = "Kaynak Çan+0" };
        var junk = Item(779, 570) with { Name = "Harp Yayı+0", Skip = true };
        var seen = Run(brain, 1, 3, t => View(t, items: [yang, junk]));
        Assert.Contains(seen, a => a is ClickAction c && c.Client == yang.Spot);
        Assert.Equal(0, Pickups(seen));
    }

    [Fact]
    public void A_name_half_under_a_junk_name_is_not_clicked_right_by_the_junks_box()
    {
        // Seen 2026-12-10 22:49: the click 2 px off the armour's name box took the armour.
        var brain = Started();
        var yang = Item(779, 500) with { Name = "Yang" };
        var junk = new ScreenItem(new Rectangle(719, 502, 120, 16), Name: "Kötü Şans Zırhı+0") with { Skip = true };
        var seen = Run(brain, 1, 3, t => View(t, items: [yang, junk]));
        var near = Rectangle.Inflate(junk.Label, 4, 4);
        Assert.DoesNotContain(seen, a => a is ClickAction c && near.Contains(c.Client));
    }

    [Fact]
    public void Two_yangs_side_by_side_are_not_clicked_while_the_others_name_is_still_being_read()
    {
        // The user 2026-12-10: "2 tane yang yan yana iken birini mouse tıklaması ile aldı. Gerek yok … Z ile hepsini toplayabilir".
        var brain = Started();
        var yang = Item(779, 500) with { Name = "Yang" };
        var seen = Run(brain, 1, 4, t => View(t, items: [yang, t < 2.2
            ? Item(779, 530) with { Reading = true }
            : Item(779, 530) with { Name = "Yang" }]));
        Assert.DoesNotContain(seen, a => a is ClickAction);
        Assert.True(Pickups(seen) > 0);
    }

    [Fact]
    public void A_name_by_it_never_read_still_gets_the_wanted_one_clicked()
    {
        var brain = Started();
        var sword = Item(779, 500) with { Name = "Kılıç+0" };
        var seen = Run(brain, 1, 5, t => View(t, items: [sword, Item(779, 530) with { Reading = true }]));
        Assert.Contains(seen, a => a is ClickAction c && c.Client == sword.Spot);
    }

    [Fact]
    public void A_yang_with_a_name_by_it_never_read_is_left_not_clicked()
    {
        // The user 2026-12-12: "arada kalan yangları almaya uğraşmasın … alamıyorsa boşa uğraşmasın devam etsin farma".
        var brain = Started();
        var yang = Item(779, 500) with { Name = "Yang" };
        var seen = Run(brain, 1, 5, t => View(t, items: [yang, Item(779, 530) with { Reading = true }]));
        Assert.DoesNotContain(seen, a => a is ClickAction);
        Assert.Contains(seen, a => a is NoteAction n && n.Text.Contains("yanga tıklanmadı"));
    }

    [Fact]
    public void A_yang_not_taken_in_a_few_seconds_is_left()
    {
        // Walked to, never taken (the keys move nothing in a test): left after 4 s, not 10.
        var brain = Started();
        var seen = Run(brain, 1, 6.5, t => View(t, items: [Item(830, 560) with { Name = "Yang" }]));
        Assert.Contains(seen, a => a is NoteAction n && n.Text.Contains("kısa sürede alınamadı"));
    }

    [Fact]
    public void A_yang_further_off_is_not_walked_to_an_item_to_sell_is()
    {
        // The user 2026-12-12: "yangı denk geldiğinde alsın, uğraşmasın" (a big axe missed walking to and fro for yang).
        var far = Item(900, 600) with { Name = "Yang" };
        var alone = Run(Started(), 1, 3, t => View(t, items: [far]));
        Assert.False(Down(alone, Profile.Keys.MoveRight) || Down(alone, Profile.Keys.MoveBack));
        var axe = Item(650, 600) with { Name = "Büyük Balta+0" };
        var both = Run(Started(), 1, 3, t => View(t, items: [far, axe]));
        Assert.True(Down(both, Profile.Keys.MoveLeft));
        Assert.False(Down(both, Profile.Keys.MoveRight));
    }

    [Fact]
    public void A_yang_left_for_the_junk_by_it_is_not_pressed_for_in_passing_when_the_junk_is_hidden()
    {
        // 2026-12-13 03:39: a yang left for the junk by it; a second later, walking by, the junk's name hidden a moment, Z
        // pressed for the yang: the junk sword taken.
        var p = new BotProfile { SkillEverySec = [0, 0, 0, 0, 0], PullGroups = false };
        var brain = Started(p);
        var yang = Item(790, 520) with { Name = "Yang" };
        var junk = Item(795, 545) with { Name = "Uzun Kılıç+0", Skip = true };
        var left = Run(brain, 1, 2, t => View(t, items: [yang, junk]));
        Assert.Contains(left, a => a is NoteAction n && n.Text.Contains("yang bırakıldı"));
        var passing = Run(brain, 2, 3.5, t => View(t, mobs: [Mob(1200, 300)], items: [yang]));
        Assert.Equal(0, Pickups(passing));
    }

    [Fact]
    public void Walking_after_a_yang_another_item_near_is_taken_first()
    {
        var brain = Started();
        var yang = Item(840, 530) with { Name = "Yang" };
        Run(brain, 1, 1.5, t => View(t, items: [yang]));
        var axe = Item(700, 560) with { Name = "Büyük Balta+0" };
        var dd = Run(brain, 1.5, 2.5, t => View(t, items: [yang, axe]));
        Assert.True(Down(dd, Profile.Keys.MoveLeft));
    }

    private static readonly ScreenMob Stone = new(new Rectangle(760, 470, 80, 12), new Point(800, 525), Metin: true);

    /// <summary>Hit at the stone from 1 s to 4 s, its bar down to <paramref name="hp"/> by 3 s; then <paramref name="after"/>.</summary>
    private static (VisionBrain Brain, List<BotAction> Seen) OnStone(double hp, Func<double, VisionView> after, double until)
    {
        var p = new BotProfile { SkillEverySec = [0, 0, 0, 0, 0], PullGroups = false, VisionPickByClick = false, Metins = MetinMode.Prefer };
        var brain = Started(p);
        var seen = Run(brain, 0, 4, t => View(t, target: t < 1 ? 0 : Math.Max(hp, 1 - (1 - hp) * (t - 1) / 2), mobs: [Stone]));
        seen.AddRange(Run(brain, 4, until, after));
        return (brain, seen);
    }

    [Fact]
    public void A_metin_stone_hit_long_and_stepped_off_a_moment_is_not_left_as_not_reached()
    {
        // 2026-12-13 03:39: hit 75 s, a step off it: at once "30 sn'de varılamadı", left with most of its hp.
        var (_, seen) = OnStone(0.95, t => t < 40
            ? View(t, target: 0.95 - (t - 4) * 0.005, mobs: [Stone])
            : View(t, target: 0, mobs: [new ScreenMob(new Rectangle(800, 520, 80, 12), new Point(840, 575), Metin: true)]), 46);
        Assert.DoesNotContain(seen, a => a is NoteAction n && n.Text.Contains("varılamadı"));
    }

    [Fact]
    public void A_metin_stone_whose_name_goes_under_the_mobs_is_hit_on_while_its_bar_shows()
    {
        // The user 2026-12-12: "metin ismi mob isimlerinin altında kalınca kesildi zannediyor ve bırakıyor".
        var (_, seen) = OnStone(0.7, t => View(t, target: 0.7 - (t - 4) * 0.01, mobs: [Mob(830, 520), Mob(770, 540)]), 12);
        Assert.DoesNotContain(seen, a => a is NoteAction n && n.Text.Contains("kırıldı"));
    }

    [Fact]
    public void A_metin_stone_bar_gone_a_moment_with_much_hp_left_is_not_broken()
    {
        var (_, seen) = OnStone(0.7, t => View(t, target: t < 5 ? 0 : 0.69, mobs: [Mob(830, 520)]), 9);
        Assert.DoesNotContain(seen, a => a is NoteAction n && n.Text.Contains("kırıldı"));
    }

    [Fact]
    public void A_metin_stone_bar_gone_after_its_hp_ran_low_is_broken()
    {
        var (_, seen) = OnStone(0.08, t => View(t, target: 0), 7);
        Assert.Contains(seen, a => a is NoteAction n && n.Text.Contains("Metin taşı kırıldı"));
    }

    [Fact]
    public void A_ground_name_not_read_yet_stays_unread_while_names_are_being_read()
    {
        Assert.True(BotEngine.StillReading(null, true, TimeSpan.FromSeconds(12), reading: true));
        Assert.False(BotEngine.StillReading(null, true, TimeSpan.FromSeconds(12), reading: false));
        Assert.True(BotEngine.StillReading(null, true, TimeSpan.FromSeconds(2), reading: false));
        Assert.False(BotEngine.StillReading("Yang", true, TimeSpan.FromSeconds(2), reading: true));
    }

    [Fact]
    public void An_unread_name_where_the_followed_item_lay_is_not_pressed_for_till_read()
    {
        // 2026-12-11 04:50: the yang taken, the junk under it seen in its place, followed on as the yang and pressed for.
        var brain = Started();
        Run(brain, 1, 1.5, t => View(t, items: [Item(779, 530) with { Name = "Yang" }]));
        var seen = Run(brain, 1.5, 4, t => View(t, items: [Item(779, 525) with { Reading = true }]));
        Assert.Equal(0, Pickups(seen));
        Assert.DoesNotContain(seen, a => a is ClickAction);
    }

    [Fact]
    public void An_unread_name_by_a_followed_item_is_not_taken_for_it()
    {
        // 2026-12-11 02:24: the yang followed gone, the unread junk by it followed on and pressed for.
        var brain = Started();
        Run(brain, 1, 1.5, t => View(t, items: [Item(779, 560) with { Name = "Yang" }]));
        var seen = Run(brain, 1.5, 4, t => View(t, items: [Item(779, 523) with { Reading = true }]));
        Assert.Equal(0, Pickups(seen));
    }

    [Fact]
    public void A_name_still_sliding_on_screen_is_not_clicked_till_it_stands()
    {
        // The game walking the character from a click: the names slide; the mouse takes a while to get there.
        var brain = Started();
        var moving = Run(brain, 1, 3, t =>
        {
            int dy = (int)((t - 1) * 40);
            return View(t, items: [Item(779, 500 + dy) with { Name = "Kaynak Çan+0" }, Item(779, 533 + dy) with { Name = "Giyotin Pala+0", Skip = true }]);
        });
        Assert.DoesNotContain(moving, a => a is ClickAction);
        var yang = Item(779, 580) with { Name = "Kaynak Çan+0" };
        var still = Run(brain, 3, 4, t => View(t, items: [yang, Item(779, 613) with { Name = "Giyotin Pala+0", Skip = true }]));
        Assert.Contains(still, a => a is ClickAction c && c.Client == yang.Spot);
    }

    [Fact]
    public void After_the_click_no_key_walks_the_character_off_the_games_own_walk_though_a_mob_comes_by_the_name()
    {
        // The user (2026-12-09): "mouse ile basarken … karakter hareket ettiriliyor ya da başka bir tuşa basılıyor".
        var brain = Started(new BotProfile { SkillEverySec = [1, 1, 0, 0, 0], PullGroups = false, VisionPickByClick = false });
        var yang = Item(779, 500) with { Name = "Kaynak Çan+0" };
        var junk = Item(779, 533) with { Name = "Giyotin Pala+0", Skip = true };
        var before = Run(brain, 1, 2.5, t => View(t, items: [yang, junk]));
        Assert.Contains(before, a => a is ClickAction c && c.Client == yang.Spot);
        // A mob comes right by the name (no free point of it left) and hits: the game's walk left alone.
        var after = Run(brain, 2.5, 6, t => View(t, hp: 1 - (t - 2.5) * 0.02, mobs: [Mob(785, 480)], items: [yang, junk]));
        int left = after.FindIndex(a => a is NoteAction n && n.Text.Contains("adı örtülü kaldı"));
        // Nothing sent while waiting for the game's walk; then left (no arrow keys to it).
        Assert.True(left >= 0);
        var meanwhile = after.Take(left).ToList();
        Assert.DoesNotContain(meanwhile, a => a is KeyDownAction);
        Assert.DoesNotContain(meanwhile, a => a is KeyTapAction);
        Assert.DoesNotContain(meanwhile, a => a is ClickAction);
    }

    [Fact]
    public void A_crowded_item_is_clicked_where_no_other_name_covers_it()
    {
        var brain = Started();
        var wanted = Item(779, 541) with { Name = "Yay+0" };
        var junk = Item(800, 541) with { Name = "Giyotin Pala+0", Skip = true };
        var actions = Run(brain, 1, 2.5, t => View(t, items: [wanted, junk]));
        var click = Assert.Single(actions.OfType<ClickAction>());
        Assert.True(wanted.Label.Contains(click.Client));
        Assert.False(junk.Label.Contains(click.Client));
    }

    [Fact]
    public void A_crowded_item_with_a_mob_by_its_name_is_not_clicked()
    {
        // A click there would go for the mob: the character walked off the other way.
        var brain = Started();
        var yang = Item(779, 470) with { Name = "Yang" };
        var junk = Item(779, 503) with { Name = "Giyotin Pala+0", Skip = true };
        var actions = Run(brain, 1, 3, t => View(t, mobs: [Mob(785, 440)], items: [yang, junk]));
        Assert.DoesNotContain(actions, a => a is ClickAction);
    }

    [Fact]
    public void A_crowded_item_not_taken_after_a_few_clicks_is_left()
    {
        var brain = Started();
        var yang = Item(779, 500) with { Name = "Kaynak Çan+0" };
        var junk = Item(779, 533) with { Name = "Giyotin Pala+0", Skip = true };
        var actions = Run(brain, 1, 12, t => View(t, items: [yang, junk]));
        Assert.Equal(3, actions.Count(a => a is ClickAction));
        Assert.Contains(actions, a => a is NoteAction n && n.Text.Contains("Dip dibe eşyalar"));
    }

    [Fact]
    public void A_crowded_item_far_off_is_walked_to_first()
    {
        var brain = Started();
        var yang = Item(779, 300) with { Name = "Kaynak Çan+0" };
        var junk = Item(779, 333) with { Name = "Giyotin Pala+0", Skip = true };
        var go = Run(brain, 1, 2, t => View(t, items: [yang, junk]));
        Assert.True(Down(go, Profile.Keys.MoveForward));
        Assert.DoesNotContain(go, a => a is ClickAction);
    }

    [Fact]
    public void A_short_break_is_taken_at_a_calm_moment_and_ended_by_a_hit()
    {
        var p = new BotProfile { Breaks = true, BreakEveryMin = 1, BreakSeconds = 20 };
        var brain = Started(p);
        var calm = Run(brain, 0, 90, t => View(t));
        Assert.Contains(calm, a => a is NoteAction n && n.Text.StartsWith("☕ Kısa mola"));
        Assert.True(brain.OnBreak || calm.Any(a => a is NoteAction n && n.Text.StartsWith("☕ Mola bitti")));
        // On a break, the HP going down: over at once.
        var other = Started(p);
        double at = 0;
        while (!other.OnBreak && at < 300)
            other.Tick(View(at += 0.5));
        Assert.True(other.OnBreak);
        var hit = other.Tick(View(at + 0.5, hp: 0.9));
        Assert.Contains(hit, a => a is NoteAction n && n.Text.Contains("Mola bitti: bir mob vuruyor"));
        Assert.False(other.OnBreak);
    }

    [Fact]
    public void The_item_walked_to_is_kept_while_its_name_is_read_again()
    {
        var brain = Started();
        // Two wanted ones, the right one nearer: walked to; its name read again on the way (Reading): still that one.
        var right = Item(900, 556) with { Name = "Yay+0" };
        var left = Item(620, 556) with { Name = "Kılıç+0" };
        Run(brain, 1, 2, t => View(t, items: [right, left]));
        var actions = Run(brain, 2.1, 3, t => View(t, items: [right with { Name = null, Reading = true }, left]));
        Assert.False(Down(actions, Profile.Keys.MoveLeft));
    }

    [Fact]
    public void Going_to_and_fro_between_items_leaves_them_for_a_while()
    {
        var brain = Started();
        var a = Item(900, 556) with { Name = "Yay+0" };
        var b = Item(640, 556) with { Name = "Kılıç+0" };
        var actions = new List<BotAction>();
        // The one walked to keeps going out of sight while the other is seen: to and fro.
        for (int k = 0; k < 8; k++)
            actions.AddRange(Run(brain, 1 + k, 1.9 + k, t => View(t, items: k % 2 == 0 ? [a] : [b])));
        Assert.Contains(actions, x => x is NoteAction n && n.Text.Contains("gidip geliyordu"));
    }

    [Fact]
    public void The_pickup_key_pressed_tells_why_and_what_lay_near()
    {
        var brain = Started();
        var wanted = Item(790, 540) with { Name = "Yay+0" };
        Run(brain, 1, 3, t => View(t, items: [wanted]));
        Assert.NotNull(brain.LastPickup);
        Assert.Contains("Yay+0", brain.LastPickup!.Value.Text);
    }

    [Fact]
    public void The_pickup_key_is_pressed_on_the_way_once_the_item_is_in_its_reach()
    {
        // ~28 px off (the key takes from further than the bot walks in): pressed while still walking in.
        var brain = Started();
        var go = brain.Tick(View(1, items: [Item(800, 540) with { Name = "Yang" }]));
        Assert.Equal(1, Pickups(go));
        Assert.True(Down(go, Profile.Keys.MoveRight));
        // One to be left lying nearer the character: not pressed (the key would take that one).
        var other = Started();
        var junk = Item(795, 556) with { Name = "Ayı Safrası+0", Skip = true };
        Assert.Equal(0, Pickups(other.Tick(View(1, items: [Item(800, 540) with { Name = "Yang" }, junk]))));
        // ~46 px off: not pressed yet (from 40 – 50 px the game took junk lying unseen; 2026-12-10).
        var far = Started();
        Assert.Equal(0, Pickups(far.Tick(View(1, items: [Item(809, 556) with { Name = "Yang" }]))));
    }

    [Fact]
    public void An_item_is_not_given_up_while_the_keys_are_held_back()
    {
        // The game not in front: the pickup key never reaches it, so no press counts (it was left as "someone else's").
        var brain = Started();
        var item = Item(779, 521) with { Name = "Yay+0" };
        var held = Run(brain, 1, 9, t => View(t, items: [item]) with { KeysHeldBack = true });
        Assert.DoesNotContain(held, a => a is NoteAction n && n.Text.Contains("alınamadı"));
        // In front again: tried, then left as before.
        var after = Run(brain, 9, 14, t => View(t, items: [item]));
        Assert.Contains(after, a => a is NoteAction n && n.Text.Contains("alınamadı"));
    }

    [Fact]
    public void An_important_item_with_junk_by_it_is_pressed_for_at_once_not_clicked()
    {
        // The user 2026-12-15: an event item with junk dropped by it was waited at (stop, then a click on its name) so
        // long the user took it; a junk taken is thrown later, the event item is worth far more.
        var junk = Item(840, 545) with { Name = "Giyotin Pala+0", Skip = true };
        var important = Item(819, 521) with { Name = "Münzevi Tavsiyesi", Important = true };
        var brain = Started();
        var actions = Run(brain, 1, 1.6, t => View(t, items: [important, junk]));
        Assert.True(Pickups(actions) >= 1);
        Assert.DoesNotContain(actions, a => a is ClickAction);
        // A plain one so: the key held back for the junk.
        var plain = Started();
        Assert.Equal(0, Pickups(Run(plain, 1, 1.6, t => View(t, items: [important with { Important = false }, junk]))));
    }

    [Fact]
    public void An_important_item_is_tried_longer_before_it_is_left()
    {
        var brain = Started();
        var important = Item(779, 521) with { Name = "Azap Yelpazesi+2", Important = true };
        var actions = Run(brain, 1, 4, t => View(t, items: [important]));
        // A plain item is left after 4 presses (~2 s); an important one still pressed.
        Assert.True(Pickups(actions) >= 5);
        Assert.DoesNotContain(actions, a => a is NoteAction n && n.Text.Contains("alınamadı"));
    }

    private static int Pickups(IEnumerable<BotAction> actions) =>
        actions.Count(a => a is KeyTapAction { Key: var k } && k == Profile.Keys.Pickup);

    [Fact]
    public void An_owned_item_still_lying_after_two_presses_is_left()
    {
        var brain = Started();
        var item = Item(779, 521, owned: true);
        var actions = new List<BotAction>();
        for (double t = 1; t < 8; t += 0.5)
            actions.AddRange(brain.Tick(View(t, items: [item])));
        Assert.Equal(2, Pickups(actions));
        Assert.DoesNotContain(actions, a => a is ClickAction);
        Assert.Contains(actions, a => a is NoteAction n && n.Text.Contains("Sahipli"));
    }

    [Fact]
    public void Someone_elses_item_the_chat_warns_of_is_left_at_once()
    {
        var brain = Started();
        brain.Tick(View(1, items: [Item(779, 521)]));
        brain.Tick(View(1.5, items: [Item(779, 521)]));
        // The chat: not the character's item: left with the next look, not pressed again.
        brain.NotMine();
        var left = brain.Tick(View(1.6, items: [Item(779, 521)]));
        Assert.Contains(left, a => a is NoteAction n && n.Text.Contains("Başkasının eşyası"));
        Assert.Equal(0, Pickups(Run(brain, 2, 4, t => View(t, items: [Item(779, 521)]))));
    }

    [Fact]
    public void An_item_not_fitting_the_bag_is_left_till_room_is_made()
    {
        var brain = Started();
        var axe = Item(779, 521) with { Name = "Büyük Balta+0" };
        brain.Tick(View(1, items: [axe]));
        brain.Tick(View(1.5, items: [axe]));
        // The chat: "Envanterde yeterli boşluk yok": left, no more presses for it.
        brain.NoRoom();
        var left = brain.Tick(View(1.6, items: [axe]));
        Assert.Contains(left, a => a is NoteAction n && n.Text.Contains("sığmıyor"));
        Assert.Equal(0, Pickups(Run(brain, 2, 70, t => View(t, items: [axe]))));
        // Room made (junk thrown): taken again.
        brain.RoomMade();
        Assert.True(Pickups(Run(brain, 70, 75, t => View(t, items: [axe]))) > 0);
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
            actions.AddRange(brain.Tick(View(t, items: [Item(779, 521)])));
        Assert.True(Up(actions, Profile.Keys.MoveRight));
        Assert.InRange(Pickups(actions), 2, 3);
        // Not taken after a few presses: left (no long fine-tuning round it).
        var left = new List<BotAction>();
        for (double t = 3; t < 5; t += 0.5)
            left.AddRange(brain.Tick(View(t, items: [Item(779, 521)])));
        Assert.Contains(left, a => a is NoteAction n && n.Text.Contains("bırakıldı"));
        Assert.False(Down(left, Profile.Keys.MoveForward) || Down(left, Profile.Keys.MoveBack));
        // Gone right after a press: told taken.
        var near = Started();
        near.Tick(View(1, items: [Item(779, 521)]));
        Assert.Contains(near.Tick(View(1.5, items: [])), a => a is NoteAction n && n.Text.Contains("alındı"));
    }

    [Fact]
    public void Walking_to_an_item_it_is_finished_though_a_mob_hits()
    {
        var brain = Started();
        Assert.True(Down(brain.Tick(View(1, items: [Item(1000, 505)])), Profile.Keys.MoveRight));
        // A mob selected and hitting (the HP a little down): the item still walked to, no attack, no turning.
        var on = Run(brain, 1.5, 3, t => View(t, hp: 1 - (t - 1) * 0.05, target: 0.8, mobs: [Mob(640, 505)], items: [Item(960, 505)]));
        Assert.Equal(BotPhase.Looting, brain.Phase);
        Assert.False(Down(on, Profile.Keys.Attack));
        Assert.False(Down(on, Profile.Keys.MoveLeft));
        Assert.DoesNotContain(on, a => a is KeyUpAction { Key: var k } && k == Profile.Keys.MoveRight);
        // The HP under the potion limit: the item left for now, the mob fought.
        Run(brain, 3, 4, t => View(t, hp: Profile.PotionHpBelow - 0.1, target: 0.8, mobs: [Mob(800, 520)], items: [Item(960, 505)]));
        Assert.NotEqual(BotPhase.Looting, brain.Phase);
    }

    [Fact]
    public void With_a_mob_hitting_an_item_to_take_is_gone_for_all_the_same()
    {
        var brain = Started();
        // Hit (the HP going down), no bar: the item near is gone for (the user: "savaşıyor isek bile o eşyanın yanına
        // gidip alacağız").
        brain.Tick(View(1, hp: 0.95, mobs: [Mob(640, 505)]));
        var fight = Run(brain, 1.5, 3, t => View(t, hp: 0.95 - (t - 1) * 0.05, mobs: [Mob(640, 505)], items: [Item(1000, 505) with { Name = "Yay+0" }]));
        Assert.Equal(BotPhase.Looting, brain.Phase);
        Assert.True(Down(fight, Profile.Keys.MoveRight));
        Assert.Contains(fight, a => a is NoteAction n && n.Text.Contains("Dövüş sırasında") && n.Text.Contains("Yay+0"));
    }

    [Fact]
    public void Standing_with_nothing_to_do_a_while_is_told_once_with_why()
    {
        var brain = Started();
        var notes = Run(brain, 1, 20, t => View(t)).OfType<NoteAction>().Where(n => n.Text.Contains("sn boş duruldu")).ToList();
        Assert.Single(notes);
        Assert.Contains("ekranda mob yok", notes[0].Text);
    }

    [Fact]
    public void In_a_crowd_a_far_item_waits_and_one_in_reach_is_taken_from_here()
    {
        ScreenMob[] crowd = [Mob(740, 520), Mob(820, 520), Mob(779, 580)];
        var brain = Started();
        brain.Tick(View(1, mobs: crowd));
        brain.Tick(View(1.5, target: 1, mobs: crowd));
        // A plain item further off, mobs all round: not walked to (taken once the fight is over).
        var far = Run(brain, 2, 4, t => View(t, target: 0.9, mobs: crowd, items: [Item(1000, 505) with { Name = "Yay+0" }]));
        Assert.False(Down(far, Profile.Keys.MoveRight));
        Assert.Contains(far, a => a is NoteAction n && n.Text.Contains("dövüş bitince"));
        // One within the key's reach: pressed from here, no walking.
        var near = Run(brain, 4, 6, t => View(t, target: 0.9, mobs: crowd, items: [Item(800, 545) with { Name = "Yay+0" }]));
        Assert.True(Pickups(near) >= 1);
        Assert.False(Down(near, Profile.Keys.MoveRight) || Down(near, Profile.Keys.MoveBack));
    }

    [Fact]
    public void In_a_fight_a_near_item_is_taken_then_the_fight_goes_on()
    {
        var brain = Started();
        brain.Tick(View(1, mobs: [Mob(800, 540)]));
        brain.Tick(View(1.5, target: 1, mobs: [Mob(800, 540)]));
        // A plain item near, the mob's bar showing: the attack let go, walked to.
        var go = brain.Tick(View(2, target: 0.9, mobs: [Mob(800, 540)], items: [Item(1000, 505) with { Name = "Yay+0" }]));
        Assert.True(Up(go, Profile.Keys.Attack));
        Assert.True(Down(go, Profile.Keys.MoveRight));
        // Next to it: Z.
        var take = Run(brain, 2.5, 4, t => View(t, target: 0.9, mobs: [Mob(800, 540)], items: [Item(779, 521) with { Name = "Yay+0" }]));
        Assert.True(Pickups(take) >= 1);
        // Taken (gone): the mob hit again.
        var back = Run(brain, 4, 6, t => View(t, target: 0.9, mobs: [Mob(800, 540)]));
        Assert.True(Down(back, Profile.Keys.Attack));
    }

    [Fact]
    public void In_a_fight_items_to_leave_or_not_read_yet_are_not_gone_for()
    {
        var brain = Started();
        brain.Tick(View(1, mobs: [Mob(800, 540)]));
        brain.Tick(View(1.5, target: 1, mobs: [Mob(800, 540)]));
        var junk = Item(1000, 505) with { Name = "Savaş Tırpanı+0", Skip = true };
        var unread = Item(1050, 520) with { Reading = true };
        var fight = Run(brain, 2, 4, t => View(t, target: 0.9, mobs: [Mob(800, 540)], items: [junk, unread]));
        Assert.False(Down(fight, Profile.Keys.MoveRight));
        Assert.NotEqual(BotPhase.Looting, brain.Phase);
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
    public void An_item_at_the_feet_whose_name_hides_is_pressed_for_not_walked_past()
    {
        // 2026-12-11 21:45: a lone yang ~40 px from the feet, its name under the mobs' names: walked over, never taken.
        var brain = Started();
        var all = new List<BotAction>();
        for (double t = 1; t < 1.3; t += 0.1)
            all.AddRange(brain.Tick(View(t, items: [Item(809, 548)])));
        Assert.DoesNotContain(all, a => a is KeyTapAction { Key: var k } && k == Profile.Keys.Pickup);
        var hidden = new List<BotAction>();
        for (double t = 1.3; t < 1.8; t += 0.1)
            hidden.AddRange(brain.Tick(View(t)));
        Assert.Contains(hidden, a => a is KeyTapAction { Key: var k } && k == Profile.Keys.Pickup);
        Assert.Contains(hidden, a => a is KeyUpAction);
    }

    [Fact]
    public void An_item_at_the_feet_whose_name_hides_is_not_pressed_for_with_junk_by_the_character()
    {
        // 2026-12-11 23:56: a pelt to be thrown 37 px off the feet, on the hidden item's other side: Z took it too.
        var brain = Started();
        var junk = Item(753, 495) with { Name = "Ayı Ayak Derisi+", Skip = true };
        var all = new List<BotAction>();
        for (double t = 1; t < 1.3; t += 0.1)
            all.AddRange(brain.Tick(View(t, items: [Item(814, 548), junk])));
        for (double t = 1.3; t < 1.8; t += 0.1)
            all.AddRange(brain.Tick(View(t, items: [junk])));
        Assert.DoesNotContain(all, a => a is KeyTapAction { Key: var k } && k == Profile.Keys.Pickup);
    }

    [Fact]
    public void An_item_by_the_character_whose_name_hides_a_moment_is_not_left_as_to_and_fro()
    {
        // Seen 2026-12-09: the item's name under the character's own a moment, again and again: left as "gidip geliyordu".
        var brain = Started();
        var all = new List<BotAction>();
        double t = 1;
        for (int round = 0; round < 5; round++)
        {
            for (double end = t + 0.5; t < end; t += 0.25)
                all.AddRange(brain.Tick(View(t, items: [Item(849, 561)])));
            for (double end = t + 1; t < end; t += 0.25)
                all.AddRange(brain.Tick(View(t, items: [Item(690, 600)])));
        }
        Assert.DoesNotContain(all, a => a is NoteAction n && n.Text.Contains("gidip geliyordu"));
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

    [Fact]
    public void The_screens_scale_is_learned_from_a_few_samples_that_agree()
    {
        var brain = new VisionBrain(() => new Config.BotProfile());
        // 0.04 little-map pixels per screen pixel at 1000 px high: the screen ~26 m high. A mistaken one (0.5) is left.
        Assert.Null(brain.ScreenScaleSample(0.5, 1000));
        string? note = null;
        foreach (double k in new[] { 0.04, 0.041, 0.039, 0.02, 0.04 })
            note ??= brain.ScreenScaleSample(k, 1000);
        Assert.NotNull(note);
        Assert.Contains("26 m", note);
        Assert.Equal(0.04, brain.MapPerScreen!.Value, 3);
    }
}
