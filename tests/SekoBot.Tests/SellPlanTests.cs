using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

public class SellPlanTests
{
    private const int Dough = 990001;

    private static Wealth.Holder Holder(string name, int count) =>
        new(name, DateTime.Now, 0, [new("Hamur", "", Dough, count, false, 100_000, Wealth.From.Sold)], null);

    private static List<SellPlan.Row> Plan(double? perDay, IReadOnlyList<SellChoice> choices, params Wealth.Holder[] holders)
    {
        var pace = new Dictionary<string, SellPlan.Pace>();
        if (perDay is double d)
            pace["Hamur"] = new([(90_000, (int)(d / SellPlan.Ours)), (50_000, 999)], 1, 10); // the cheap ones don't count
        var sell = new SellList.Row("Hamur", "", Dough, holders.Sum(h => h.Lines[0].Count), "", 89_999, true, null, null, 0, false);
        return SellPlan.Of(holders, [sell], pace, new Dictionary<string, ItemStats>(), choices);
    }

    [Fact]
    public void Only_what_goes_in_two_days_is_put_up_shared_by_what_each_has()
    {
        var rows = Plan(60, [], Holder("Ali", 450), Holder("Veli", 150));
        Assert.Equal((90, 30), (rows.Single(r => r.Who == "Ali").Put, rows.Single(r => r.Who == "Veli").Put));
        Assert.Equal(10, rows[0].Days!.Value, 3);
        Assert.Equal(60, rows[0].PerDay!.Value, 3);
    }

    [Fact]
    public void All_of_it_where_the_market_takes_it_and_a_few_where_nothing_is_known()
    {
        Assert.Equal(20, Plan(60, [], Holder("Ali", 20))[0].Put);
        var few = Plan(null, [], Holder("Ali", 20))[0];
        Assert.Equal(SellPlan.Unknown, few.Put);
        Assert.Null(few.Days);
    }

    [Fact]
    public void A_huge_stack_or_a_cleared_shop_is_no_pace()
    {
        var now = DateTime.Now;
        MarketSale Sale(string who, string name, int count, int hours) => new(now.AddHours(-hours), MarketSale.Sold, who, name, "", 100, count);
        List<MarketSale> sales = [Sale("Can", "Hamur", 10, 48), Sale("Ali", "Hamur", 10, 20), Sale("Veli", "Hamur", 900, 10),
            .. Enumerable.Range(0, 12).Select(i => Sale("Bora", i < 3 ? "Hamur" : "Taş", 500, 5))];
        var pace = SellPlan.Paces(sales, _ => false, now)["Hamur"];
        Assert.Equal(10, pace.Usual);
        Assert.Equal((10 + 10 + 30) / 2d * SellPlan.Ours, pace.PerDay(100), 2);
        Assert.Equal(0, pace.PerDay(200));
    }

    [Theory]
    [InlineData(new[] { 1, 1, 1 }, 2, 2)]
    [InlineData(new[] { 5, 0 }, 9, 5)]
    [InlineData(new[] { 7, 5, 3 }, 10, 10)]
    public void Shares_add_up_and_nobody_puts_more_than_there_is(int[] have, int room, int all)
    {
        int[] puts = SellPlan.Share(have, room);
        Assert.Equal(all, puts.Sum());
        Assert.All(puts.Zip(have), p => Assert.InRange(p.First, 0, p.Second));
    }

    [Fact]
    public void The_users_own_price_count_and_no_win()
    {
        var mine = new SellChoice { Who = "Ali", Vnum = Dough, Price = 95_000, Count = 500 };
        var rows = Plan(60, [mine, new SellChoice { Who = "Veli", Vnum = Dough, Out = true }], Holder("Ali", 30), Holder("Veli", 10));
        Assert.Equal((30, 95_000d), (rows[0].Put, rows[0].Price)); // no more than there is
        Assert.True(rows[1].Out);
        Assert.Equal(0, rows[1].All);
    }

    [Fact]
    public void A_choice_is_kept_and_gone_when_taken_back()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        var choice = new SellChoice { Who = "Ali", Vnum = Dough, Price = 5 };
        SellPlan.Set(folder, choice);
        SellPlan.Set(folder, choice with { Price = 7 });
        Assert.Equal(7, Assert.Single(SellPlan.Load(folder)).Price);
        SellPlan.Set(folder, choice with { Price = null });
        Assert.Empty(SellPlan.Load(folder));
    }

    [Fact]
    public void A_full_disk_is_told_once_a_day_or_when_it_halves()
    {
        const long gb = 1024L * 1024 * 1024;
        var now = new DateTime(2026, 1, 1, 12, 0, 0);
        string? Say(long free, long size, (DateTime, long)? told = null) => DiskWatch.Say("PC", "C:\\", free * gb, size * gb, told, now);
        Assert.Null(Say(42, 931));
        Assert.Contains("19 GB", Say(19, 931));
        Assert.Null(Say(18, 931, (now.AddHours(-2), 19 * gb)));
        Assert.NotNull(Say(9, 931, (now.AddHours(-2), 19 * gb)));
        Assert.NotNull(Say(18, 931, (now.AddHours(-25), 19 * gb)));
        Assert.Null(Say(12, 60));
        Assert.NotNull(Say(5, 60));
    }
}
