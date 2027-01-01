using SekoBot.Bot;
using Xunit;
using Kind = SekoBot.Bot.PotionPlan.Kind;

namespace SekoBot.Tests;

/// <summary>The yang shared between HP (30) and MP (120) potions.</summary>
public class PotionPlanTests
{
    private static Kind Hp(int have, int used = 0, int want = 1000) => new("HP", have, want, 30, used);
    private static Kind Mp(int have, int used = 0, int want = 1000) => new("MP", have, want, 120, used);

    [Fact]
    public void Enough_yang_fills_both()
    {
        Assert.Equal([1000, 1000], PotionPlan.Targets([Hp(40), Mp(10)], 200_000));
        Assert.Equal([1000, 1000], PotionPlan.Targets([Hp(40, 500), Mp(10, 5)], 200_000));
    }

    [Fact]
    public void Little_yang_is_shared_evenly()
    {
        Assert.Equal([300, 300], PotionPlan.Targets([Hp(0), Mp(0)], 45_000));
        // The one there is more of waits for the other.
        Assert.Equal([403, 88], PotionPlan.Targets([Hp(403), Mp(38)], 6_000));
        Assert.Equal([403, 38], PotionPlan.Targets([Hp(403), Mp(38)], 0));
        Assert.Empty(PotionPlan.Targets([], 1000));
    }

    [Fact]
    public void The_kind_drunk_slower_gets_less_but_never_next_to_nothing()
    {
        var kinds = new[] { Hp(50, used: 440), Mp(50, used: 20) };
        var t = PotionPlan.Targets(kinds, 15_000);
        Assert.InRange(t[0], 370, 380);
        Assert.InRange(t[1], 90, 95);
        Assert.True((t[0] - 50) * 30 + (t[1] - 50) * 120 <= 15_000);
    }

    [Fact]
    public void Hp_potions_come_first_while_there_are_few()
    {
        Assert.Equal([90, 10], PotionPlan.Targets([Hp(50), Mp(10)], 1_200));
        Assert.Equal([100, 50], PotionPlan.Targets([Hp(50), Mp(10)], 6_300));
        // MyRaven 2027-01-01 04:32, as it drinks: mana for the same while as HP.
        var t = PotionPlan.Targets([Hp(49, used: 440), Mp(14, used: 100)], 5_852);
        Assert.InRange(t[0], 140, 160);
        Assert.InRange(t[1], 33, 40);
    }

    [Fact]
    public void No_walk_for_a_handful()
    {
        Assert.False(PotionPlan.WorthTrip([Hp(403), Mp(38)], 3_000, 50));   // 25 mana potions
        Assert.True(PotionPlan.WorthTrip([Hp(403), Mp(38)], 7_500, 50));
        Assert.False(PotionPlan.WorthTrip([Hp(403), Mp(60)], 90_000, 50));  // none runs low
        Assert.False(PotionPlan.WorthTrip([Hp(45, 400), Mp(300, 20)], 2_000, 50));
        Assert.True(PotionPlan.WorthTrip([Hp(15, 400), Mp(300, 20)], 2_000, 50)); // nearly out: a few will do
        Assert.True(PotionPlan.WorthTrip([Hp(40, want: 100)], 3_000, 50));
    }
}
