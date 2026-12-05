using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>Farming from the picture alone: what the bot does by what the screen shows.</summary>
public class VisionBrainTests
{
    private const int W = 1558, H = 1000;
    private static readonly BotProfile Profile = new() { SkillEverySec = [0, 0, 0, 0, 0] };

    private static VisionBrain Started(BotProfile? p = null)
    {
        var brain = new VisionBrain(() => p ?? Profile);
        brain.Start(TimeSpan.Zero);
        return brain;
    }

    private static VisionView View(double t, double? hp = 1, double? mp = 1, double target = 0,
        ScreenMob[]? mobs = null, ScreenItem[]? items = null, double? slide = null) =>
        new(new GameState(TimeSpan.FromSeconds(t), W, H, hp, mp, target, 0), mobs ?? [], items ?? [], slide);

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

    [Fact]
    public void The_nearest_mob_is_clicked_then_attacked_while_its_bar_shows()
    {
        var brain = Started();
        var click = Assert.Single(brain.Tick(View(1, mobs: [Mob(1200, 200), Mob(820, 560)])).OfType<FindTargetAction>());
        Assert.Equal(new Point(820, 560), click.Candidate);
        click.Completion!.TrySetResult(true);
        var fight = brain.Tick(View(2, target: 1, mobs: [Mob(820, 560)]));
        Assert.Contains(fight, a => a is KeyDownAction { Key: var k } && k == Profile.Keys.Attack);
        Assert.Equal(BotPhase.Fighting, brain.Phase);
        // Killed: the key let go, the pickup key pressed.
        var after = brain.Tick(View(5, target: 0));
        Assert.Contains(after, a => a is KeyUpAction { Key: var k } && k == Profile.Keys.Attack);
        Assert.Contains(after, a => a is KeyTapAction { Key: var k } && k == Profile.Keys.Pickup);
        Assert.Equal(1, brain.Kills);
    }

    [Fact]
    public void An_empty_hp_bar_for_a_moment_stops_the_bot()
    {
        var brain = Started();
        Assert.DoesNotContain(brain.Tick(View(1, hp: 0)), a => a is StopAction);
        Assert.Contains(brain.Tick(View(3.5, hp: 0)), a => a is StopAction);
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
    public void An_owned_item_still_lying_after_a_try_is_left()
    {
        var brain = Started();
        var item = Item(860, 540, owned: true);
        Assert.Contains(brain.Tick(View(1, items: [item])), a => a is ClickAction);
        // Still there after the try (someone else's): left, not clicked again.
        var actions = new List<BotAction>();
        for (double t = 4; t < 12; t += 0.5)
            actions.AddRange(brain.Tick(View(t, items: [item])));
        Assert.DoesNotContain(actions, a => a is ClickAction);
        Assert.Contains(actions, a => a is NoteAction n && n.Text.Contains("Sahipli"));
    }

    [Fact]
    public void A_free_item_is_tried_twice()
    {
        var brain = Started();
        var item = Item(860, 540);
        int clicks = 0;
        for (double t = 1; t < 12; t += 0.5)
            clicks += brain.Tick(View(t, items: [item])).Count(a => a is ClickAction);
        Assert.Equal(2, clicks);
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
    public void A_target_not_going_down_while_the_ground_stays_is_stuck()
    {
        var brain = Started();
        var actions = new List<BotAction>();
        for (double t = 1; t < 7; t += 0.5)
            actions.AddRange(brain.Tick(View(t, target: 0.8, slide: 0)));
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
        Assert.Equal(3, presses); // 0, 30, 60 s
    }
}
