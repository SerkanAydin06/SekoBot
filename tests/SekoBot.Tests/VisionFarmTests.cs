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
        MapFix? map = null, ScreenSlot[]? skills = null, double? slide = null, bool leafy = false,
        SekoBot.Vision.DeathWindow death = SekoBot.Vision.DeathWindow.None) =>
        new(new GameState(TimeSpan.FromSeconds(t), W, H, hp, 1, target, 0), mobs ?? [], [], slide, Death: death, Map: map, Skills: skills, Leafy: leafy);

    private static MapFix At(double t, int x, int y) => new(x, y, TimeSpan.FromSeconds(t));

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
    public void The_bag_due_it_walks_out_of_the_area_first_then_back()
    {
        var p = Plain(leash: 10); // 10 m: ~15 px; out past it by 12 m: ~33 px
        var brain = Started(p);
        brain.Tick(View(1, map: At(1, 0, 0)));
        brain.HoldPull = brain.GoOutside = true;
        var first = brain.Tick(View(2, map: At(2, 5, 0)));
        Assert.True(Note(first, "dışına çıkılıyor"));
        Assert.False(brain.Outside);
        Assert.False(brain.Waiting);
        // Past the limit: not walked back (it is going out on purpose).
        var past = brain.Tick(View(3, map: At(3, 20, 0)));
        Assert.False(brain.Returning);
        Assert.False(Note(past, "merkeze dönülüyor"));
        Assert.False(brain.Outside);
        // Far enough: the bag may be emptied here, the spot kept.
        var there = brain.Tick(View(4, map: At(4, 40, 0)));
        Assert.True(brain.Outside);
        Assert.True(brain.Waiting);
        Assert.True(Note(there, "eşyalar burada atılacak"));
        Assert.Single(brain.Dumps);
        // Emptied: back to the area.
        brain.HoldPull = brain.GoOutside = false;
        // (a look at the windows may come first)
        for (double t = 30; t < 60 && !brain.Returning; t += 0.5)
            brain.Tick(View(t, map: At(t, 40, 0)));
        Assert.True(brain.Returning);
    }

    [Fact]
    public void Walking_out_stuck_it_tries_another_way()
    {
        var p = Plain(leash: 10);
        var brain = Started(p);
        brain.Tick(View(1, map: At(1, 0, 0)));
        brain.HoldPull = brain.GoOutside = true;
        var actions = new List<BotAction>();
        // Not getting further out (a tree in the way).
        for (double t = 2; t < 40 && !Note(actions, "başka yönden"); t += 0.5)
            actions.AddRange(brain.Tick(View(t, map: At(t, 5, 0))));
        Assert.True(Note(actions, "başka yönden"));
        Assert.False(brain.Outside);
    }

    [Fact]
    public void The_bag_due_with_no_area_known_it_is_emptied_where_it_stands()
    {
        var p = Plain(leash: 0);
        var brain = Started(p);
        brain.HoldPull = brain.GoOutside = true;
        brain.Tick(View(1));
        Assert.True(brain.Outside);
        Assert.True(brain.Waiting);
        Assert.Empty(brain.Dumps);
    }

    [Fact]
    public void Walking_out_too_long_it_is_emptied_where_it_stands()
    {
        var p = Plain(leash: 10);
        var brain = Started(p);
        brain.Tick(View(1, map: At(1, 0, 0)));
        brain.HoldPull = brain.GoOutside = true;
        brain.Tick(View(2, map: At(2, 5, 0)));
        var late = new List<BotAction>();
        for (double t = 2 + VisionBrain.OutsideMost.TotalSeconds; t < 100 && !brain.Outside; t += 0.5)
            late.AddRange(brain.Tick(View(t, map: At(t, 10, 0))));
        Assert.True(brain.Outside);
        Assert.True(Note(late, "çıkılamadı"));
    }

    [Fact]
    public void With_no_mob_on_screen_it_walks_round_the_area_without_turning_the_camera()
    {
        var p = Plain(leash: 40);
        var brain = Started(p);
        var actions = new List<BotAction>();
        for (double t = 1; t < 4; t += 0.4)
            actions.AddRange(brain.Tick(View(t, map: At(t, 0, (int)(-2 * t)), slide: 5)));
        Assert.True(Down(actions, p.Keys.MoveForward));
        Assert.Equal(BotPhase.Moving, brain.Phase);
        Assert.DoesNotContain(actions, a => a is KeyHoldAction h && h.Key == p.Keys.RotateCamera);
    }

    [Fact]
    public void In_a_calm_moment_the_character_and_inventory_windows_are_opened_and_looked_at()
    {
        var p = Plain(leash: 40);
        var brain = Started(p);
        var actions = new List<BotAction>();
        for (double t = 1; t < 50; t += 0.2)
            actions.AddRange(brain.Tick(View(t, map: At(t, 0, 0), slide: 5)));
        var shots = actions.OfType<ShotAction>().Select(s => s.Name).ToList();
        Assert.Equal(["karakter-penceresi-1", "karakter-penceresi-2", "envanter", "envanter-2", "envanter-3", "envanter-4"], shots.Take(6));
        // Nothing clicked in the inventory but its page buttons; no Esc (it would close the inventory too).
        Assert.DoesNotContain(actions, a => a is KeyTapAction { Key: var e } && e == p.Keys.CloseWindow);
        // Each window opened and closed again.
        Assert.Equal(2, actions.Count(a => a is KeyTapAction { Key: var k } && k == p.Keys.Character));
        // The inventory's key only to open it (here the picture never shows it open, so it isn't "closed" again).
        Assert.Equal(1, actions.Count(a => a is KeyTapAction { Key: var k } && k == p.Keys.Inventory));
        Assert.False(brain.Looking);
    }

    [Fact]
    public void Stuck_in_a_tree_it_walks_out_the_way_it_came_and_marks_nothing()
    {
        var p = Plain(leash: 40);
        var brain = Started(p);
        var actions = new List<BotAction>();
        // Walking north (forward), then the place stops moving with the key still held.
        for (double t = 1; t <= 3; t += 0.4)
            actions.AddRange(brain.Tick(View(t, map: At(t, 0, -(int)(5 * t)), slide: 5)));
        for (double t = 3.4; t <= 7; t += 0.4)
            actions.AddRange(brain.Tick(View(t, map: At(t, 0, -15), slide: 5)));
        Assert.True(Note(actions, "Takıldı"));
        // The obstacles are only the user's (the live map): nothing marked by the bot.
        Assert.Empty(brain.BadSpots);
        // Out the way it came (south: the back key).
        Assert.True(Down(actions.SkipWhile(a => a is not NoteAction n || !n.Text.Contains("Takıldı")), p.Keys.MoveBack));
    }

    [Fact]
    public void Standing_still_with_the_game_not_in_front_is_no_catch()
    {
        var p = Plain(leash: 40);
        var brain = Started(p);
        var actions = new List<BotAction>();
        for (double t = 1; t <= 3; t += 0.4)
            actions.AddRange(brain.Tick(View(t, map: At(t, 0, -(int)(5 * t)), slide: 5)));
        // The keys held back (another window in front): the place doesn't move, nothing marked.
        for (double t = 3.4; t <= 9; t += 0.4)
            actions.AddRange(brain.Tick(View(t, map: At(t, 0, -15), slide: 0) with { KeysHeldBack = true }));
        Assert.Empty(brain.BadSpots);
        Assert.False(Note(actions, "Takıldı"));
    }

    [Fact]
    public void Leaves_over_the_screen_a_while_it_gets_out_and_marks_nothing()
    {
        var p = Plain(leash: 40);
        var brain = Started(p);
        var actions = new List<BotAction>();
        for (double t = 1; t <= 6; t += 0.4)
            actions.AddRange(brain.Tick(View(t, map: At(t, 0, -(int)(3 * t)), slide: 5, leafy: t > 2)));
        Assert.True(Note(actions, "yapraklarla kaplı"));
        Assert.Empty(brain.BadSpots);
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
    public void An_unknown_skill_is_tried_in_a_crowd_learned_as_an_attack_then_used_only_in_crowds()
    {
        var p = Plain(leash: 0);
        var brain = Started(p);
        // F2 has a skill, not on at the top left: not pressed with no one round (an area skill would be wasted).
        Assert.DoesNotContain(brain.Tick(View(1, skills: Slots((false, false, null), (true, true, false)))), a => a is KeyTapAction);
        // Hitting three round the character: pressed to see what it is.
        var ready = Slots((false, false, null), (true, true, false));
        ScreenMob[] three = [Mob(800, 540), Mob(760, 560), Mob(820, 500)];
        brain.Tick(View(2, target: 0.9, mobs: three, skills: ready));
        var tried = brain.Tick(View(2.5, target: 0.85, mobs: three, skills: ready));
        Assert.Contains(tried, a => a is KeyTapAction { Key: var k } && k == p.Keys.Skills[1]);
        // Its slot went dark, no buff at the top left: an attack skill.
        brain.Tick(View(3, target: 0.8, mobs: three, skills: Slots((false, false, null), (true, false, false))));
        var learned = brain.Tick(View(5.5, target: 0.7, mobs: three, skills: ready));
        Assert.Equal(VisionBrain.SkillKind.Attack, brain.KindOf(1));
        Assert.True(Note(learned, "saldırı/alan skili"));
        // One mob only: not pressed.
        var one = new List<BotAction>();
        for (double t = 10; t < 14; t += 0.5)
            one.AddRange(brain.Tick(View(t, target: 0.9 - (t - 10) / 20, mobs: [Mob(800, 540)], skills: ready)));
        Assert.DoesNotContain(one, a => a is KeyTapAction { Key: var k } && k == p.Keys.Skills[1]);
        // Three again: pressed.
        var crowd = new List<BotAction>();
        for (double t = 14; t < 16; t += 0.5)
            crowd.AddRange(brain.Tick(View(t, target: 0.5, mobs: three, skills: ready)));
        Assert.Contains(crowd, a => a is KeyTapAction { Key: var k } && k == p.Keys.Skills[1]);
    }

    private static float[] Icon(int seed)
    {
        var r = new Random(seed);
        return Enumerable.Range(0, 196).Select(_ => (float)r.Next(256)).ToArray();
    }

    [Fact]
    public void A_skill_learned_once_is_known_again_by_its_picture()
    {
        var book = new VisionSkillBook();
        var buff = Icon(1);
        var area = Icon(2);
        book.Learn(buff, VisionBrain.SkillKind.Buff);
        book.Learn(area, VisionBrain.SkillKind.Attack);
        var p = Plain(leash: 0);
        var brain = new VisionBrain(() => p) { SkillBook = book };
        brain.Start(TimeSpan.FromSeconds(-10));
        ScreenSlot[] slots = [new(true, true, null, buff), new(true, true, null, area)];
        var seen = new List<BotAction>();
        foreach (var t in new[] { -10.0, -5, 1 })
            seen.AddRange(brain.Tick(View(t, skills: slots)));
        Assert.Equal(VisionBrain.SkillKind.Buff, brain.KindOf(0));
        Assert.Equal(VisionBrain.SkillKind.Attack, brain.KindOf(1));
        Assert.True(Note(seen, "resminden tanındı"));
        // Another skill put in F2: not known any more.
        brain.Tick(View(2, skills: [new(true, true, null, buff), new(true, true, null, Icon(3))]));
        Assert.Equal(VisionBrain.SkillKind.Unknown, brain.KindOf(1));
    }

    [Fact]
    public void At_the_start_the_windows_are_looked_at_then_the_buff_pressed_then_farmed()
    {
        var p = Plain(leash: 0);
        var book = new VisionSkillBook();
        var buff = Icon(1);
        book.Learn(buff, VisionBrain.SkillKind.Buff);
        var brain = new VisionBrain(() => p) { SkillBook = book, LookAtStart = true };
        brain.Start(TimeSpan.FromSeconds(-10));
        ScreenSlot[] off = [new(true, true, false, buff)], on = [new(true, false, true, buff)];
        var all = new List<BotAction>();
        all.AddRange(brain.Tick(View(-10, skills: off)));
        all.AddRange(brain.Tick(View(-5, skills: off)));
        double t = 0;
        for (; t < 16 && brain.Starting == VisionBrain.StartStep.Look; t += 0.25)
            all.AddRange(brain.Tick(View(t, mobs: [Mob(1100, 300)], skills: off)));
        // C first, then I; nothing walked to meanwhile, the buff not pressed yet.
        int c = all.FindIndex(a => a is KeyTapAction k && k.Key == p.Keys.Character);
        int i = all.FindIndex(a => a is KeyTapAction k && k.Key == p.Keys.Inventory);
        Assert.InRange(c, 0, i - 1);
        // Each page's picture taken with the mouse off the window (an item's card over the slots, 2026-12-11 23:13).
        foreach (int shot in Enumerable.Range(0, all.Count).Where(k => all[k] is ShotAction { Name: var n } && n.StartsWith("envanter")))
            Assert.IsType<HoverAction>(all.Take(shot).Last(a => a is ClickAction or HoverAction));
        Assert.DoesNotContain(all, a => a is KeyTapAction k && k.Key == p.Keys.Skills[0]);
        Assert.True(!(Down(all, p.Keys.MoveForward) || Down(all, p.Keys.MoveRight)), string.Join(" / ", all));
        Assert.Equal(VisionBrain.StartStep.Buff, brain.Starting);
        // The buff pressed, its picture at the top left: farmed.
        var buffing = new List<BotAction>();
        for (double u = t; u < t + 1; u += 0.25)
            buffing.AddRange(brain.Tick(View(u, mobs: [Mob(1100, 300)], skills: off)));
        Assert.Contains(buffing, a => a is KeyTapAction k && k.Key == p.Keys.Skills[0]);
        var farm = brain.Tick(View(t + 1.5, mobs: [Mob(1100, 300)], skills: on));
        Assert.Equal(VisionBrain.StartStep.Done, brain.Starting);
        Assert.True(Note(farm, "Başlangıç tamam"));
    }

    [Fact]
    public void At_the_start_a_bar_left_selected_doesnt_stop_the_windows_nor_starts_gathering()
    {
        var p = Plain(leash: 0, pull: true);
        var brain = new VisionBrain(() => p) { LookAtStart = true };
        brain.Start(TimeSpan.FromSeconds(-10));
        var all = new List<BotAction>();
        // A mob's bar showing from before, mobs near, the HP full (nothing hitting).
        for (double t = -10; t < 12; t += 0.25)
            all.AddRange(brain.Tick(View(t, target: 0.9, mobs: [Mob(800, 540), Mob(1100, 300), Mob(500, 750)])));
        Assert.Contains(all, a => a is KeyTapAction k && k.Key == p.Keys.Character);
        // Gathered only once the start is done.
        var notes = all.OfType<NoteAction>().Select(n => n.Text).ToList();
        int done = notes.FindIndex(n => n.Contains("Başlangıç tamam")), gather = notes.FindIndex(n => n.Contains("toplanıyor"));
        Assert.True(done >= 0 && (gather < 0 || gather > done), string.Join(" / ", notes));
        Assert.DoesNotContain(notes, n => n.Contains("zaten vuruyor"));
    }

    [Fact]
    public void Hit_while_the_windows_are_looked_at_they_are_closed_and_a_potion_drunk()
    {
        // 2026-12-13 04:13: C and I looked at among the bears after an update, the HP from full to 0, nothing done.
        var p = Plain(leash: 0);
        var brain = new VisionBrain(() => p) { LookAtStart = true };
        brain.Start(TimeSpan.FromSeconds(-10));
        brain.Tick(View(-10));
        double t = -10;
        bool opened = false;
        for (; t < 0 && !opened; t += 0.25)
            opened = brain.Tick(View(t)).Any(a => a is KeyTapAction k && k.Key == p.Keys.Character);
        Assert.True(opened);
        var hit = new List<BotAction>();
        double hp = 1;
        for (double u = t; u < t + 6; u += 0.25, hp = Math.Max(0.1, hp - 0.03))
            hit.AddRange(brain.Tick(View(u, hp: hp, mobs: [Mob(800, 540)])));
        // The window closed by its key, a potion drunk, the mob hit.
        Assert.Contains(hit, a => a is KeyTapAction k && k.Key == p.Keys.Character);
        Assert.Contains(hit, a => a is KeyTapAction k && k.Key == p.Keys.HpPotion);
        Assert.Contains(hit, a => a is KeyDownAction k && k.Key == p.Keys.Attack);
    }

    [Fact]
    public void At_the_start_hit_after_the_windows_the_buff_is_pressed_while_fighting()
    {
        var p = Plain(leash: 0);
        var book = new VisionSkillBook();
        var buff = Icon(1);
        book.Learn(buff, VisionBrain.SkillKind.Buff);
        var brain = new VisionBrain(() => p) { SkillBook = book, LookAtStart = true };
        brain.Start(TimeSpan.FromSeconds(-10));
        ScreenSlot[] off = [new(true, true, false, buff)];
        brain.Tick(View(-10, skills: off));
        double t = 0;
        for (; t < 16 && brain.Starting == VisionBrain.StartStep.Look; t += 0.25)
            brain.Tick(View(t, skills: off));
        // Hit now (the HP going down, a mob on the character): the buff still pressed.
        var fight = new List<BotAction>();
        double hp = 1;
        for (double u = t; u < t + 2; u += 0.25, hp -= 0.03)
            fight.AddRange(brain.Tick(View(u, hp: hp, target: 0.9, mobs: [Mob(800, 540)], skills: off)));
        Assert.Contains(fight, a => a is KeyTapAction k && k.Key == p.Keys.Skills[0]);
    }

    [Fact]
    public void A_mob_hitting_already_others_near_are_gathered_too()
    {
        var p = Plain(leash: 0, pull: true);
        var brain = Started(p);
        // One mob hitting (its bar showing) next to the character, two more a little away: they are gathered too.
        var hit = brain.Tick(View(1, target: 0.9, mobs: [Mob(800, 540), Mob(1100, 300), Mob(500, 750)]));
        Assert.True(Note(hit, "toplanıyor"));
        Assert.Equal(VisionBrain.PullState.Pulling, brain.Pulling);
        // The HP low: no gathering started.
        var low = Started(p);
        low.Tick(View(1, hp: 0.5, target: 0.9, mobs: [Mob(800, 540), Mob(1100, 300), Mob(500, 750)]));
        Assert.NotEqual(VisionBrain.PullState.Pulling, low.Pulling);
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
    public void After_dying_fewer_mobs_are_gathered_and_none_for_a_while()
    {
        var p = Plain(leash: 0, pull: true);
        var brain = Started(p);
        brain.Tick(View(1, mobs: [Mob(800, 540), Mob(1100, 300)]));
        Assert.Equal(VisionBrain.PullState.Pulling, brain.Pulling);
        brain.Tick(View(2, hp: 0, mobs: [Mob(800, 540)]));
        var dead = brain.Tick(View(4.5, hp: 0, mobs: [Mob(800, 540)]));
        Assert.True(Note(dead, "mob toplama 2 dakika yapılmayacak"));
        Assert.Equal(VisionBrain.PullFirst - 2, brain.PullWant);
        // Back up: no gathering for a while.
        brain.Tick(View(30, hp: 1, mobs: [Mob(1100, 300)]));
        brain.Tick(View(60, hp: 1, mobs: [Mob(1100, 300)]));
        Assert.NotEqual(VisionBrain.PullState.Pulling, brain.Pulling);
    }

    [Fact]
    public void A_trip_walks_the_kept_way_past_the_area_limit_and_ends_there()
    {
        var p = Plain(leash: 10); // 10 m: ~15 px; the way goes 60 px out
        var brain = Started(p);
        brain.Tick(View(1, map: At(1, 0, 0)));
        brain.StartTrip([new Point(0, 0), new Point(0, -20), new Point(0, -40), new Point(0, -60)], "satıcıya");
        Assert.True(brain.Tripping);
        // The side panel's status line says so (its phase alone said "Mob arıyor").
        Assert.Equal("🚶 Satıcıya yoldan gidiliyor", brain.DoingText);
        var all = new List<BotAction>();
        double t = 1.5;
        for (int y = 0; y >= -60 && !brain.TripDone; y -= 4, t += 0.4)
            all.AddRange(brain.Tick(View(t, map: At(t, 0, y), slide: 4)));
        Assert.True(brain.TripDone);
        Assert.False(brain.TripFailed);
        Assert.False(brain.Tripping);
        Assert.True(Note(all, "Satıcıya gidiliyor"));
        Assert.True(Note(all, "Satıcıya varıldı"));
        Assert.StartsWith("👁 ", brain.DoingText);
        // Never pulled back to the farm area on the way.
        Assert.False(Note(all, "Farm alanının dışına"));
        // Arrived: the keys let go.
        Assert.True(Up(all, p.Keys.MoveForward));
    }

    [Fact]
    public void A_taught_route_s_bend_is_not_cut_short()
    {
        // The user (2026-12-14): the route drawn is kept to; a later point nearer than the next isn't walked to straight.
        foreach (bool strict in new[] { true, false })
        {
            var brain = Started(Plain(leash: 10));
            brain.Tick(View(1, map: At(1, 0, 0)));
            brain.StartTrip([new Point(0, 0), new Point(0, -40), new Point(20, -40), new Point(20, 0)], "satıcıya", strict);
            brain.Tick(View(1.5, map: At(1.5, 0, 0)));
            Assert.Equal(strict ? 1 : 3, brain.TripPoint);
        }
    }

    [Fact]
    public void Dead_on_a_trip_it_walks_on_while_the_hp_fills()
    {
        // The user (2026-12-09): back up on the way, the potions drunk walking on to where it was going, no standing still.
        var p = Plain(leash: 10);
        var brain = Started(p);
        brain.Tick(View(1, map: At(1, 0, 0)));
        brain.StartTrip([new Point(0, 0), new Point(0, -40), new Point(0, -80), new Point(0, -120)], "farm alanına");
        double t = 1.5;
        int y = 0;
        for (; t < 4; t += 0.4, y -= 4)
            brain.Tick(View(t, map: At(t, 0, y), slide: 4));
        for (double d = t; d < t + 3; d += 0.5)
            brain.Tick(View(d, map: At(d, 0, y), death: VisionDeath(d < t + 2)));
        t += 3;
        var up = new List<BotAction>();
        for (double end = t + 4; t < end; t += 0.4, y -= 4)
            up.AddRange(brain.Tick(View(t, hp: 0.3, map: At(t, 0, y), slide: 4)));
        Assert.True(brain.Tripping);
        Assert.True(Down(up, p.Keys.MoveForward), string.Join(" | ", up));
        Assert.False(Up(up, p.Keys.MoveForward));
        Assert.Contains(up, a => a is KeyTapAction { Key: var k } && k == p.Keys.HpPotion);
        Assert.False(Down(up, p.Keys.Attack));
    }

    private static SekoBot.Vision.DeathWindow VisionDeath(bool waiting) =>
        waiting ? SekoBot.Vision.DeathWindow.Waiting : SekoBot.Vision.DeathWindow.Ready;

    [Fact]
    public void A_trip_with_the_little_map_unread_too_long_is_given_up()
    {
        var p = Plain(leash: 10);
        var brain = Started(p);
        brain.Tick(View(1, map: At(1, 0, 0)));
        brain.StartTrip([new Point(0, -60)], "satıcıya");
        brain.Tick(View(2, map: At(2, 0, 0)));
        brain.Tick(View(10));
        Assert.False(brain.TripFailed);
        var late = brain.Tick(View(40));
        Assert.True(brain.TripFailed);
        Assert.True(Note(late, "okunamadı"));
    }

    [Fact]
    public void A_trip_stuck_behind_something_goes_round_it_sideways()
    {
        var p = Plain(leash: 0);
        var brain = Started(p);
        brain.Tick(View(1, map: At(1, 0, 0)));
        brain.StartTrip([new Point(0, -80)], "satıcıya");
        // Walking north (forward): learned which way the keys walk.
        double t = 1.5;
        for (int y = 0; y >= -8; y -= 2, t += 0.5)
            brain.Tick(View(t, map: At(t, 0, y), slide: 4));
        Assert.True(brain.HeadingKnown);
        // Then held there (a mob, a player in the way): a step back, then sideways.
        var stuck = new List<BotAction>();
        for (double end = t + 5; t < end; t += 0.5)
            stuck.AddRange(brain.Tick(View(t, map: At(t, 0, -8), slide: 4)));
        Assert.True(Note(stuck, "dolaşılıyor"), string.Join(" / ", stuck.OfType<NoteAction>().Select(n => n.Text)));
        Assert.Contains(stuck, a => a is KeyHoldAction k && k.Key == p.Keys.MoveBack);
        stuck.AddRange(brain.Tick(View(t, map: At(t, 0, -8), slide: 4)));
        t += 0.5;
        int back = stuck.FindIndex(a => a is KeyHoldAction k && k.Key == p.Keys.MoveBack);
        var after = stuck.Skip(back + 1).ToList();
        Assert.True(Down(after, p.Keys.MoveLeft) || Down(after, p.Keys.MoveRight), string.Join(" / ", after));
        // Past it: on to the goal again (forward).
        var on = new List<BotAction>();
        for (double end = t + 3; t < end; t += 0.5)
            on.AddRange(brain.Tick(View(t, map: At(t, 4, -12), slide: 4)));
        Assert.True(Down(on, p.Keys.MoveForward));
        Assert.True(brain.Tripping);
    }

    [Fact]
    public void A_trip_walking_without_getting_nearer_is_told_and_given_up_after_two_minutes()
    {
        // Seen 2026-12-09: walking 8 minutes at a time, the place on the little map changing but never nearer.
        var p = Plain(leash: 0);
        var brain = Started(p);
        brain.Tick(View(1, map: At(1, 0, 0)));
        brain.StartTrip([new Point(0, -80)], "satıcıya");
        var all = new List<BotAction>();
        double t = 1.5;
        for (int k = 0; t < 1.5 + 115; k++, t += 0.5)
            all.AddRange(brain.Tick(View(t, map: At(t, k % 2 == 0 ? 0 : 6, 0), slide: 4)));
        Assert.False(brain.TripFailed);
        Assert.True(Note(all, "🚶 Yol: satıcıya kalan"), string.Join(" / ", all.OfType<NoteAction>().Select(n => n.Text)));
        for (int k = 0; !brain.TripFailed && t < 1.5 + 130; k++, t += 0.5)
            all.AddRange(brain.Tick(View(t, map: At(t, k % 2 == 0 ? 0 : 6, 0), slide: 4)));
        Assert.True(brain.TripFailed);
        Assert.True(brain.TripStalled);
        Assert.True(Note(all, "2 dakikadır yaklaşılmıyor"));
        Assert.False(brain.HeadingKnown);
    }

    [Fact]
    public void The_forward_key_walking_nowhere_the_way_is_learned_with_another_key()
    {
        // 2026-12-14: the forward key walked into a bridge's railing; only forward was pressed to learn the keys' way, the
        // place never moved, the bot stood there over an hour.
        var p = Plain(leash: 0);
        var brain = Started(p);
        var all = brain.Tick(View(1, map: At(1, 0, 0)));
        brain.StartTrip([new Point(0, -80)], "satıcıya");
        double t = 1.5;
        for (; t < 4.5; t += 0.25)
            all.AddRange(brain.Tick(View(t, map: At(t, 0, 0), slide: 0)));
        Assert.True(Down(all, p.Keys.MoveForward));
        Assert.True(Down(all, p.Keys.MoveRight));
        Assert.True(Note(all, "başka tuşla deneniyor"));
        Assert.False(brain.HeadingKnown);
        // The right key walks east on the little map: the way learned, then walked by it (north: forward, the camera not turned).
        int x = 0;
        var after = new List<BotAction>();
        for (; t < 7 && !brain.HeadingKnown; t += 0.25)
            after.AddRange(brain.Tick(View(t, map: At(t, x += 2, 0), slide: 4)));
        Assert.True(brain.HeadingKnown);
        Assert.InRange(brain.Heading!.Value, -0.3, 0.3);
    }

    [Fact]
    public void A_trip_stuck_right_by_the_seller_counts_as_arrived()
    {
        var p = Plain(leash: 0);
        var brain = Started(p);
        brain.Tick(View(1, map: At(1, 0, 0)));
        brain.StartTrip([new Point(0, -9)], "satıcıya");
        var all = new List<BotAction>();
        for (double t = 1.5; t < 8 && !brain.TripDone; t += 0.5)
            all.AddRange(brain.Tick(View(t, map: At(t, 0, -1), slide: 4)));
        Assert.True(brain.TripDone);
        Assert.True(Note(all, "Satıcıya varıldı"));
    }
}

public class VisionLeavesTests
{
    private const int W = 1558, H = 1000;
    private static readonly BotProfile P = new() { SkillEverySec = [0, 0, 0, 0, 0], PullGroups = false, VisionPickByClick = false };

    private static List<BotAction> Walk(ScreenMob mob, double target)
    {
        var brain = new VisionBrain(() => P);
        brain.Start(TimeSpan.FromSeconds(-10));
        var all = new List<BotAction>();
        for (double t = -10; t < 8; t += 0.25)
        {
            var map = new MapFix(100 + (int)(t * 2), 100, TimeSpan.FromSeconds(t));
            all.AddRange(brain.Tick(new VisionView(new GameState(TimeSpan.FromSeconds(t), W, H, 1, 1, t > 0 ? target : 0, 0),
                [mob], [], null, Map: map, Leafy: t > 0)));
        }
        return all;
    }

    private static bool LeftLeaves(List<BotAction> all) => all.Any(a => a is NoteAction n && n.Text.Contains("yapraklarla"));

    [Fact]
    public void Walking_in_leaves_with_no_mob_round_it_gets_out()
    {
        // (A mob far off, walked to through a tree.)
        Assert.True(LeftLeaves(Walk(new ScreenMob(new Rectangle(1160, 160, 80, 12), new Point(1200, 200)), 0)));
    }

    [Fact]
    public void Fighting_at_a_bushs_edge_the_fight_is_not_dropped_for_the_leaves()
    {
        // 2026-12-12: 32 fights a day dropped for "in a tree", the character at a bush's edge, every mob in sight.
        Assert.False(LeftLeaves(Walk(new ScreenMob(new Rectangle(860, 480, 80, 12), new Point(900, 520)), 0.8)));
    }
}

public class VisionFarFromAreaTests
{
    [Theory]
    // 2026-12-13 02:46: started by the town, the M map said 188 m from the area (10 m limit): by the road at once.
    [InlineData(188, 10, true)]
    [InlineData(93, 10, true)]
    [InlineData(25, 10, false)]
    [InlineData(45, 30, false)]
    public void Far_from_the_area_on_the_map_goes_back_by_the_road(double metres, double leash, bool far)
    {
        Assert.Equal(far, SekoBot.Bot.BotEngine.FarFromArea(metres, leash));
    }
}
