using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

public class FlipsTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 12, 0, 0);

    private static MarketListing For(string owner, string name, double price, int count = 1, double hoursAgo = 1) =>
        new(name, count, (long)(price * count), price, "", owner.GetHashCode(), owner, 0, 0, Now.AddHours(-hoursAgo));

    /// <summary>Two sold a day for four days, by five sellers.</summary>
    private static List<MarketSale> Sold(string name, double price) =>
        [.. Enumerable.Range(0, 8).Select(i => new MarketSale(Now.AddDays(-4).AddHours(i * 12), MarketSale.Sold, "satıcı" + i % 5, name, "", price + i, 1))];

    [Fact]
    public void Cheap_ones_are_bought_only_as_many_as_really_sell()
    {
        var all = new List<MarketListing>
        {
            For("Ali", "Taş", 30_000), For("Veli", "Taş", 20_000, 2), For("Can", "Taş", 40_000, 9), For("Ece", "Taş", 90_000),
            For("Ben", "Taş", 1_000), For("Eski", "Taş", 1_000, hoursAgo: 30), For("Ali", "Az Satılan", 1_000), For("Ali", "Çöp", 1_000),
        };
        List<MarketSale> sales = [.. Sold("Taş", 100_000), .. Sold("Çöp", 100_000), .. Sold("Az Satılan", 100_000).Take(3)];
        var row = Assert.Single(Flips.Of(all, sales, o => o == "Ben", n => n == "Çöp", Now));
        Assert.Equal(["Veli", "Ali"], row.Buy.Select(l => l.Owner));        // 4 in two days: the 9 of Can don't fit
        Assert.Equal((3, 70_000.0, 1), (row.Pieces, row.Cost, row.Left));
        Assert.InRange(row.Profit, 214_000, 216_000);

        var little = Assert.Single(Flips.Within([row], 45_000));
        Assert.Equal((40_000.0, 2), (little.Cost, little.Left));
        Assert.Empty(Flips.Within([row], 10_000));
    }

    [Fact]
    public void Recommendations_are_told_once_and_judged_after_three_days()
    {
        string file = Path.Combine(Directory.CreateTempSubdirectory("firsat").FullName, "pazar-firsatlar-shop.json");
        FlipCard.Pick Pick(string name, int pieces, double daysAgo) => new($"{name}|{daysAgo}", Now.AddDays(-daysAgo), name, 100, pieces, 50);
        Assert.Equal(2, FlipCard.Add(file, [Pick("Taş", 3, 4), Pick("Çan", 3, 4)], Now).Count);
        Assert.Single(FlipCard.Add(file, [Pick("Taş", 3, 4), Pick("Taş", 1, 1)], Now));
        List<MarketSale> sales = [.. Enumerable.Range(0, 200).Select(i => new MarketSale(Now.AddDays(-2).AddMinutes(i), MarketSale.Sold, "s" + i, "Başka", "", 5, 1)),
            new(Now.AddDays(-3), MarketSale.Sold, "a", "Taş", "", 98, 2), new(Now.AddDays(-2), MarketSale.Sold, "b", "Taş", "", 120, 1),
            new(Now.AddDays(-2), MarketSale.Sold, "a", "Çan", "", 60, 9), new(Now.AddHours(-5), MarketSale.Sold, "a", "Çan", "", 100, 9)];
        var result = FlipCard.Judge(FlipCard.Load(file), sales, Now);
        Assert.Equal(new FlipCard.Result(2, 1, 1, Now.AddDays(2)), result);     // Çan sold for less, and too late
        Assert.Equal(0, FlipCard.Judge(FlipCard.Load(file), [.. sales.Skip(150)], Now).Judged); // the market hardly watched
    }

    [Fact]
    public void A_shop_cleared_out_at_once_did_not_sell()
    {
        List<MarketSale> sales = [.. Sold("Taş", 10_000).Select(s => s with { Seller = "tek" }),
            .. Enumerable.Range(0, 40).Select(i => new MarketSale(Now.AddDays(-1).AddHours(i / 10), MarketSale.Sold, "toplayan" + i / 10, "Taş", "", 900_000, 1))];
        Assert.Empty(Flips.Of([For("Ali", "Taş", 100_000)], sales, _ => false, _ => false, Now));
    }
}
