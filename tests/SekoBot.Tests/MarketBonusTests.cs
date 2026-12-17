using SekoBot.Bot;
using SekoBot.Config;
using Xunit;

namespace SekoBot.Tests;

/// <summary>
/// 2026-12-17, the user: "sadece tek hp bonuslu bi item fiyatı ile hp ve 4 başka efsunlu itemin fiyatı aynı olamaz":
/// items with many bonuses get a guessed worth, wanted items can ask for bonuses.
/// </summary>
public class MarketBonusTests
{
    private static string Shop(int id, string owner, params (string Name, long Price, string Bonuses)[] items) =>
        $$"""{"id":{{id}},"owner":"{{owner}}","items":[{{string.Join(",", items.Select(i => $$"""{"name":"{{i.Name}}","vnum":1,"count":1,"price":{{i.Price}},"bonuses":"{{i.Bonuses}}"}"""))}}]}""";

    private static MarketBook Book(params string[] shops) => MarketBook.FromJson($$"""{"map":"shop","shops":[{{string.Join(",", shops)}}]}""")!;

    /// <summary>A made-up market where every thing has its price: HP makes an item dearer, critical much more.</summary>
    private static double Worth(int item, int level, int hp, int exp, int crit, int slow) =>
        (item == 0 ? 2_000_000 : 8_000_000) * Math.Pow(1.3, level) * (1 + hp / 1000.0) * (1 + exp / 15.0) * (1 + crit / 2.0) * (1 + slow / 40.0);

    private static List<(string Name, string Bonuses, double Price, string Seller)> Market(int count)
    {
        var random = new Random(7);
        var list = new List<(string, string, double, string)>();
        for (int i = 0; i < count; i++)
        {
            int item = random.Next(2), level = random.Next(10), hp = 500 * random.Next(1, 5), exp = random.Next(5, 16), crit = random.Next(2, 11), slow = random.Next(1, 9);
            double price = Worth(item, level, hp, exp, crit, slow) * (0.85 + random.NextDouble() * 0.3) * (i % 40 == 0 ? 50 : 1); // some parked
            list.Add(($"{(item == 0 ? "Ayakkabı" : "Kolye")}+{level}", $"Max. HP +{hp}, EXP bonusu +{exp}, Kritik vuruş şansı +{crit}, Yavaşlatma şansı +{slow}", price, "satıcı" + i % 60));
        }
        return list;
    }

    [Fact]
    public void Many_bonuses_are_priced_by_what_each_of_them_adds()
    {
        var it = MarketEstimate.Learn(Market(800))!;
        Assert.InRange(it.Spread, 1.2, 2);
        foreach (var (hp, crit) in new[] { (500, 2), (1500, 6), (2000, 10) })
        {
            double worth = Worth(0, 4, hp, 10, crit, 5), guess = it.Of("Ayakkabı+4", $"Kritik vuruş şansı +{crit}, Max. HP +{hp}, EXP bonusu +10, Yavaşlatma şansı +5")!.Value;
            Assert.InRange(guess / worth, 0.6, 1.6);
        }
        // A higher bonus is worth more, another item its own price.
        Assert.True(it.Of("Ayakkabı+4", "Max. HP +2000, EXP bonusu +10, Kritik vuruş şansı +5") > it.Of("Ayakkabı+4", "Max. HP +500, EXP bonusu +10, Kritik vuruş şansı +5") * 1.5);
        Assert.True(it.Of("Kolye+4", "Max. HP +500, EXP bonusu +10, Kritik vuruş şansı +5") > it.Of("Ayakkabı+4", "Max. HP +500, EXP bonusu +10, Kritik vuruş şansı +5") * 2);
    }

    [Fact]
    public void Nothing_is_guessed_without_enough_to_learn_from()
    {
        Assert.Null(MarketEstimate.Learn(Market(60)));
        Assert.Null(MarketEstimate.Learn([]));
        var it = MarketEstimate.Learn(Market(800))!;
        Assert.Null(it.Of("Ayakkabı+4", "Max. HP +1500"));                                             // one bonus: has a market price
        Assert.Null(it.Of("Miğfer+4", "Max. HP +1500, EXP bonusu +10, Kritik vuruş şansı +5"));        // never seen
        Assert.Null(it.Of("Ayakkabı+4", "Max. HP +1500, EXP bonusu +10, Zeka +12"));                   // a bonus never seen
    }

    [Fact]
    public void Prices_that_follow_nothing_give_no_guess()
    {
        var random = new Random(3);
        Assert.Null(MarketEstimate.Learn(Market(400).Select(l => (l.Name, l.Bonuses, Math.Exp(8 + random.NextDouble() * 13), l.Seller))));
    }

    [Fact]
    public void A_wanted_item_can_ask_for_bonuses()
    {
        var want = new MarketWant { Name = "ayakkabı", Bonuses = [new() { Name = "Max. HP", Min = 1500 }] };
        Assert.True(want.Matches("Tunç Ayakkabı+0", "EXP bonusu +10, Max. HP +1500"));
        Assert.True(want.Matches("Tunç Ayakkabı+0", "Max. HP +2000"));
        Assert.False(want.Matches("Tunç Ayakkabı+0", "Max. HP +1000"));
        Assert.False(want.Matches("Tunç Ayakkabı+0", "Max. SP +2000"));
        Assert.False(want.Matches("Tunç Ayakkabı+0", ""));
        Assert.False(want.Matches("Tunç Kolye+0", "Max. HP +2000"));
        Assert.Equal("ayakkabı (Max. HP ≥ 1500)", want.Label());
        Assert.True(new MarketWant { Name = "Ayakkabı" }.Matches("Tunç Ayakkabı+0", "Zeka +2"));
        // Two bonuses: both.
        want.Bonuses.Add(new() { Name = "EXP bonusu", Min = 10 });
        Assert.True(want.Matches("Tunç Ayakkabı+0", "EXP bonusu +10, Max. HP +1500"));
        Assert.False(want.Matches("Tunç Ayakkabı+0", "EXP bonusu +8, Max. HP +1500"));
    }

    [Fact]
    public void The_same_item_with_other_bonuses_is_another_entry()
    {
        MarketWant W(int hp, long max) => new() { Name = "Ayakkabı", MaxPrice = max, Bonuses = [new() { Name = "Max. HP", Min = hp }] };
        Assert.True(W(1500, 1).SameAs(W(1500, 2)));
        Assert.False(W(1500, 1).SameAs(W(2000, 1)));
        Assert.False(W(1500, 1).SameAs(new MarketWant { Name = "Ayakkabı" }));
    }

    [Fact]
    public void The_cheapest_with_the_bonus_is_found_not_the_cheapest_of_the_name()
    {
        var book = Book(Shop(1, "a", ("Ayakkabı+0", 1_000, ""), ("Ayakkabı+0", 5_000, "Max. HP +1000")),
            Shop(2, "b", ("Ayakkabı+0", 900_000, "Max. HP +2000")), Shop(3, "c", ("Ayakkabı+0", 400_000, "Max. HP +1500")));
        var found = book.Cheapest(new MarketWant { Name = "Ayakkabı", Bonuses = [new() { Name = "Max. HP", Min = 1500 }] });
        Assert.Equal("c", found!.Owner);
        Assert.Null(book.Cheapest(new MarketWant { Name = "Ayakkabı", Bonuses = [new() { Name = "Max. HP", Min = 2500 }] }));
        Assert.Equal("a", book.Cheapest(new MarketWant { Name = "Ayakkabı" })!.Owner);
    }
}
