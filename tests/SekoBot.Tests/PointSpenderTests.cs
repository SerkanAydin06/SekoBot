using System.Drawing;
using System.Windows.Forms;
using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

/// <summary>Stat and skill points spent in the chosen order, each click checked before the next.</summary>
public class PointSpenderTests
{
    private static Dictionary<StatKind, int> Stats(int attack, int hp = 4, int mana = 3, int defence = 3) =>
        new() { [StatKind.Attack] = attack, [StatKind.Hp] = hp, [StatKind.Mana] = mana, [StatKind.Defence] = defence };

    private static readonly Dictionary<StatKind, Rectangle> Plus = new()
    {
        [StatKind.Hp] = new(300, 200, 16, 16), [StatKind.Mana] = new(300, 220, 16, 16), [StatKind.Attack] = new(300, 240, 16, 16), [StatKind.Defence] = new(300, 260, 16, 16),
    };

    private static readonly Rectangle BodyPlus = new(500, 300, 14, 14), HitPlus = new(500, 340, 14, 14);

    /// <summary>A game that does what is clicked.</summary>
    private sealed class Game(int stat, int skill, int attack = 31)
    {
        public int Stat = stat, Skill = skill, Body = 2, Hit = 1;
        public Dictionary<StatKind, int> Now = Stats(attack);
        public bool Character, Skills, Swapped, Dead;
        public int Clicks;
        public PointsView View => new(Stat, Skill, new Dictionary<StatKind, int>(Now),
            [new SkillPointView(1, "Güçlü vuruş", Hit, Skills && Skill > 0 ? HitPlus : null), new SkillPointView(2, "Güçlü beden", Body, Skills && Skill > 0 && Body < 17 ? BodyPlus : null)],
            Character, Skills, Character && Stat > 0 ? Plus : null, Character ? new Rectangle(350, 400, 40, 20) : null);

        public void Do(BotAction action, KeyBindings keys)
        {
            if (action is KeyTapAction key)
            {
                if (key.Key == keys.Character) Character = !Character;
                else if (key.Key == Keys.Escape) { if (Skills) Skills = false; else Character = false; }
            }
            else if (action is ClickAction click)
            {
                Clicks++;
                if (Dead) return;
                if (Character && new Rectangle(350, 400, 40, 20).Contains(click.Client)) Skills = true;
                foreach (var (kind, at) in Plus)
                    if (Character && Stat > 0 && at.Contains(click.Client)) { Stat--; Now[Swapped ? StatKind.Defence : kind]++; }
                if (Skills && Skill > 0 && BodyPlus.Contains(click.Client)) { Skill--; Body++; }
                if (Skills && Skill > 0 && HitPlus.Contains(click.Client)) { Skill--; Hit++; }
            }
        }
    }

    private static PointSpender Play(Game game, BotProfile p, double seconds = 60)
    {
        var spender = new PointSpender();
        spender.Start(TimeSpan.Zero);
        for (double t = 0; t < seconds && spender.Active; t += 0.05)
            foreach (var action in spender.Tick(TimeSpan.FromSeconds(t), game.View, p, () => game.View))
                game.Do(action, p.Keys);
        return spender;
    }

    [Fact]
    public void Every_point_goes_to_the_first_choice_and_the_windows_are_closed()
    {
        var game = new Game(6, 2);
        var spender = Play(game, new BotProfile());
        Assert.False(spender.Active);
        Assert.Null(spender.Problem);
        Assert.Equal((37, 4, 3, 3), (game.Now[StatKind.Attack], game.Now[StatKind.Hp], game.Now[StatKind.Mana], game.Now[StatKind.Defence]));
        Assert.Equal((4, 1), (game.Body, game.Hit));
        Assert.False(game.Character || game.Skills);
        Assert.Contains("Saldırı (STR) +6", spender.Given);
        Assert.Contains("Güçlü beden +2", spender.Given);
    }

    [Fact]
    public void The_second_choice_gets_points_once_the_first_is_full()
    {
        var game = new Game(3, 2, attack: 89) { Body = 16 };
        var spender = Play(game, new BotProfile { StatFirst = (int)StatKind.Attack, StatSecond = (int)StatKind.Hp, SkillSecond = "Güçlü vuruş" });
        Assert.Null(spender.Problem);
        Assert.Equal((90, 6), (game.Now[StatKind.Attack], game.Now[StatKind.Hp]));
        Assert.Equal((17, 2), (game.Body, game.Hit));
    }

    [Fact]
    public void A_point_that_went_elsewhere_ends_it_after_that_one_point()
    {
        var game = new Game(6, 2) { Swapped = true };
        var spender = Play(game, new BotProfile());
        Assert.True(spender.Wrong);
        Assert.Equal(5, game.Stat);
        Assert.Equal(2, game.Skill);
        Assert.False(game.Character);
    }

    [Fact]
    public void Clicks_that_dont_count_are_given_up_on()
    {
        var game = new Game(6, 0) { Dead = true };
        var spender = Play(game, new BotProfile());
        Assert.NotNull(spender.Problem);
        Assert.False(spender.Wrong);
        Assert.Equal(2, game.Clicks);
        Assert.False(game.Character);
    }

    [Fact]
    public void Clicks_never_made_are_no_failure_of_the_button()
    {
        // The game couldn't be brought to the front: the executor ends the click unsent.
        var game = new Game(6, 0);
        var p = new BotProfile();
        var spender = new PointSpender();
        int refused = 0;
        void Run(bool front)
        {
            spender.Start(TimeSpan.Zero);
            for (double t = 0; t < 60 && spender.Active; t += 0.05)
                foreach (var action in spender.Tick(TimeSpan.FromSeconds(t), game.View, p, () => game.View))
                    if (!front && action is ClickAction click)
                    {
                        refused++;
                        click.Completion!.TrySetResult(false);
                    }
                    else
                    {
                        game.Do(action, p.Keys);
                        action.Completion?.TrySetResult(true);
                    }
        }
        Run(front: false);
        Assert.True(spender.Blocked);
        Assert.Contains("öne getirilemediği", spender.Problem);
        Assert.Equal((2, 6, false), (refused, game.Stat, game.Character));
        Run(front: true);
        Assert.False(spender.Blocked);
        Assert.Null(spender.Problem);
        Assert.Equal(0, game.Stat);
    }

    [Fact]
    public void An_attack_closes_the_windows_without_another_point()
    {
        var game = new Game(6, 2);
        var p = new BotProfile();
        var spender = new PointSpender();
        spender.Start(TimeSpan.Zero);
        for (double t = 0; t < 30 && spender.Active; t += 0.05)
        {
            if (game.Stat == 4) spender.Abort("saldırı geldi");
            foreach (var action in spender.Tick(TimeSpan.FromSeconds(t), game.View, p)) game.Do(action, p.Keys);
        }
        Assert.False(spender.Active || game.Character);
        Assert.Equal(4, game.Stat);
    }

    [Fact]
    public void Nothing_is_guessed_when_the_usual_stat_isnt_clear()
    {
        Assert.Equal(StatKind.Attack, PointPlan.NextStat(new BotProfile(), Stats(31)));
        Assert.Equal(StatKind.Mana, PointPlan.NextStat(new BotProfile(), Stats(3, 4, 40)));
        Assert.Equal(StatKind.None, PointPlan.NextStat(new BotProfile { StatSecond = (int)StatKind.Hp }, Stats(12, 10)));
        Assert.Equal(StatKind.None, PointPlan.NextStat(new BotProfile(), Stats(6)));
        Assert.Equal(StatKind.None, PointPlan.NextStat(new BotProfile { StatFirst = (int)StatKind.Attack }, Stats(90)));
    }

    [Fact]
    public void A_skill_without_its_plus_is_full_only_from_level_17_on()
    {
        var p = new BotProfile { SkillSecond = "Güçlü vuruş" };
        SkillPointView hit = new(1, "Güçlü vuruş", 1, HitPlus);
        Assert.Equal(2, PointPlan.NextSkill(p, [hit, new(2, "Güçlü Beden", 9)], true)!.Id);
        Assert.Equal(1, PointPlan.NextSkill(p, [hit, new(2, "Güçlü beden", 17)], true)!.Id);
        Assert.Equal(2, PointPlan.NextSkill(p, [hit, new(2, "Güçlü beden", 17)], false)!.Id);
        Assert.Equal(1, PointPlan.NextSkill(p, [hit, new(2, "Güçlü beden", 20)], false)!.Id);
        Assert.Null(PointPlan.NextSkill(new BotProfile(), [hit], true)); // not this character's
    }

    [Fact]
    public void The_game_s_own_window_is_read_right()
    {
        // As drawn for a character with 4 points to give (seen 2027-01-01).
        var texts = new Dictionary<StatKind, Rectangle> { [StatKind.Attack] = new(272, 305, 10, 10), [StatKind.Hp] = new(275, 276, 5, 10), [StatKind.Mana] = new(258, 291, 5, 10), [StatKind.Defence] = new(258, 320, 5, 10) };
        Rectangle hp = new(234, 275, 13, 13), mana = new(274, 289, 13, 13), attack = new(232, 304, 13, 13), defence = new(274, 319, 13, 13);
        var plus = GameWorldReader.MatchRows(texts, [hp, mana, attack, defence]);
        Assert.Equal((hp, mana, attack, defence), (plus[StatKind.Hp], plus[StatKind.Mana], plus[StatKind.Attack], plus[StatKind.Defence]));
        var stats = Stats(40);
        Assert.Equal(4, GameWorldReader.Trusted(plus, stats, [(0, texts[StatKind.Attack])]).Count); // the points written nowhere
        Assert.Equal(4, GameWorldReader.Trusted(plus, stats, [(40, new(200, 305, 12, 10)), (40, new(200, 276, 12, 10))]).Count);
        Assert.False(GameWorldReader.Trusted(plus, stats, [(40, new(200, 276, 12, 10))]).ContainsKey(StatKind.Attack)); // beside HP's "+" only
    }

    [Fact]
    public void Each_number_gets_the_button_on_its_own_line()
    {
        var texts = new Dictionary<StatKind, Rectangle> { [StatKind.Hp] = new(250, 200, 30, 16), [StatKind.Attack] = new(250, 240, 30, 16), [StatKind.Mana] = new(250, 300, 30, 16) };
        var found = GameWorldReader.MatchRows(texts, [new(330, 200, 16, 16), new(290, 201, 16, 16), new(290, 239, 16, 16)]);
        Assert.Equal(new Rectangle(290, 201, 16, 16), found[StatKind.Hp]);
        Assert.Equal(new Rectangle(290, 239, 16, 16), found[StatKind.Attack]);
        Assert.False(found.ContainsKey(StatKind.Mana));
        Assert.Equal(31, GameWorldReader.LeadingNumber(" 31 (+5)"));
        Assert.Null(GameWorldReader.LeadingNumber("STR"));
    }
}
