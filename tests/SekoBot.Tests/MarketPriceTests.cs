using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

/// <summary>
/// The market price odd listings don't move (2026-12-01, the user: "normal fiyatı 1m olan eşyayı biri 100m'ye ya da
/// 9999999999'a koyunca ortalama fırlıyor, bot normal fiyatı kelepir sanıyor"), and bonused items priced apart.
/// </summary>
public class MarketPriceTests
{
    private static string Shop(int id, string owner, params (string Name, long Price, string Bonuses)[] items) =>
        $$"""{"id":{{id}},"owner":"{{owner}}","items":[{{string.Join(",", items.Select(i => $$"""{"name":"{{i.Name}}","vnum":1,"count":1,"price":{{i.Price}},"bonuses":"{{i.Bonuses}}"}"""))}}]}""";

    private static MarketBook Book(params string[] shops) => MarketBook.FromJson($$"""{"map":"shop","shops":[{{string.Join(",", shops)}}]}""")!;

    [Fact]
    public void Parked_prices_dont_move_the_market_price()
    {
        // Seven sellers at about 1m, three parking the item at 100m and 9999999999.
        var price = MarketPrice.Of([(900_000, "a"), (1_000_000, "b"), (1_000_000, "c"), (1_050_000, "d"), (1_100_000, "e"), (950_000, "f"),
            (1_200_000, "g"), (100_000_000, "h"), (100_000_000, "i"), (9_999_999_999, "j")])!;
        Assert.InRange(price.Market, 1_000_000, 1_100_000);
        Assert.Equal(3, price.Parked);
        Assert.Equal(10, price.Sellers);
        Assert.True(price.High < 2_000_000);
    }

    [Fact]
    public void A_parked_price_is_not_taken_for_the_market_price_among_few_sellers()
    {
        // 2026-12-18: Mavi İksir(K) at 90 a piece and one at 10 million was "10 million"; Kırmızı İksir(B) "615.615".
        var blue = MarketPrice.Of([.. Enumerable.Repeat((90.0, "a"), 8), (10_000_000.0, "b")])!;
        Assert.Equal(90, blue.Market);
        var red = MarketPrice.Of([(277.775, "a"), (450.0, "b"), (615_615.0, "c"), (10_000_000.0, "d")])!;
        Assert.InRange(red.Market, 277, 450);
        Assert.Equal(2, red.Parked);
    }

    [Fact]
    public void One_seller_with_many_listings_counts_once()
    {
        var listings = Enumerable.Repeat((50_000_000.0, "spam"), 20).Concat([(1_000_000.0, "a"), (1_100_000.0, "b"), (900_000.0, "c")]);
        var price = MarketPrice.Of(listings)!;
        Assert.Equal(4, price.Sellers);
        Assert.InRange(price.Market, 900_000, 1_100_000);
    }

    [Fact]
    public void The_usual_price_holds_against_a_day_of_odd_prices()
    {
        Assert.Equal(1_000_000, MarketPrice.Usual(5_000_000, [1_000_000, 950_000, 1_050_000, 1_000_000]));
        Assert.Equal(700, MarketPrice.Usual(700, []));
    }

    [Fact]
    public void A_normal_price_is_no_deal_when_others_park_the_item_dear()
    {
        var book = Book(Shop(1, "a", ("Kılıç+5", 1_000_000, "")), Shop(2, "b", ("Kılıç+5", 1_100_000, "")), Shop(3, "c", ("Kılıç+5", 950_000, "")),
            Shop(4, "d", ("Kılıç+5", 100_000_000, "")), Shop(5, "e", ("Kılıç+5", 9_999_999_999, "")));
        var s = book.Stats().Single();
        Assert.False(BotEngine.IsDeal(1_000_000, s, 40));
        Assert.True(BotEngine.IsDeal(500_000, s, 40));
    }

    [Fact]
    public void Bonused_items_are_priced_apart_by_plus_bonus_and_value()
    {
        var book = Book(
            Shop(1, "a", ("Kılıç+9", 2_000_000, ""), ("Kılıç+9", 50_000_000, "EXP bonusu +10")),
            Shop(2, "b", ("Kılıç+9", 2_100_000, ""), ("Kılıç+9", 45_000_000, "EXP bonusu +12")),
            Shop(3, "c", ("Kılıç+9", 1_900_000, ""), ("Kılıç+9", 3_000_000, "Ortalama zarar +5")),
            Shop(4, "d", ("Kılıç+7", 900_000, "")));
        var stats = book.Stats().ToDictionary(s => s.Name);
        Assert.Equal(["Kılıç+7", "Kılıç+9", "Kılıç+9 ✦ EXP bonusu +10", "Kılıç+9 ✦ EXP bonusu +12", "Kılıç+9 ✦ Ortalama zarar +5"], stats.Keys.Order().ToArray());
        Assert.InRange(stats["Kılıç+9"].Average, 1_900_000, 2_100_000);
        // The order of the bonuses doesn't make another group; a value does.
        Assert.Equal(MarketPrice.Key("Kılıç+9", "Ortalama zarar +5, EXP bonusu +10"), MarketPrice.Key("Kılıç+9", "EXP bonusu +10, Ortalama zarar +5"));
        Assert.NotEqual(MarketPrice.Key("Kılıç+9", "EXP bonusu +10"), MarketPrice.Key("Kılıç+9", "EXP bonusu +12"));
        Assert.Equal([("Ortalama zarar", 26), ("Beceri hasarı", -13)], MarketPrice.Bonuses("Ortalama zarar +26, Beceri hasarı -13"));
    }

    [Fact]
    public void A_better_bonus_is_priced_by_its_own_value_or_at_least_as_the_nearest_poorer_ones()
    {
        var book = Book(
            Shop(1, "a", ("Ayakkabı+0", 200_000, "Max. HP +1000"), ("Ayakkabı+0", 300_000, "Max. HP +1500")),
            Shop(2, "b", ("Ayakkabı+0", 210_000, "Max. HP +1000"), ("Ayakkabı+0", 320_000, "Max. HP +1500")),
            Shop(3, "c", ("Ayakkabı+0", 190_000, "Max. HP +1000"), ("Ayakkabı+0", 310_000, "Max. HP +1500")),
            Shop(4, "d", ("Ayakkabı+0", 3_300_000, "Max. HP +2000"), ("Ayakkabı+0", 100_000, "Max. HP +500")));
        var stats = book.Stats().ToDictionary(s => s.Name);
        var own = stats["Ayakkabı+0 ✦ Max. HP +1000"];
        Assert.Equal(200_000, own.Comparable!.Average);
        var best = stats["Ayakkabı+0 ✦ Max. HP +2000"];
        Assert.False(best.Sure);
        Assert.Equal(310_000, best.Comparable!.Average); // the +1500 ones, not the +1000
        // Written down and read back with such prices in it.
        Assert.Equal(8, MarketBook.FromJson(book.ToJson())!.Items);
        // The poorest has nothing under it: the better ones' prices say nothing of it.
        Assert.Null(stats["Ayakkabı+0 ✦ Max. HP +500"].Comparable);
        Assert.False(BotEngine.IsDeal(190_000, own.Comparable, 40));
        Assert.True(BotEngine.IsDeal(150_000, best.Comparable, 40));
    }

    [Fact]
    public void A_minus_bonus_isnt_taken_for_better_than_none()
    {
        IReadOnlyList<(double, string)> plain = [(1_000_000, "a"), (1_000_000, "b"), (1_000_000, "c")];
        Assert.Equal(1_000_000, MarketPrice.Floor("EXP bonusu +10", [("EXP bonusu +8", plain)])!.Market);
        Assert.Null(MarketPrice.Floor("EXP bonusu +10, Beceri hasarı -13", [("EXP bonusu +10", plain)]));
        Assert.Null(MarketPrice.Floor("EXP bonusu +10", [("", plain)])); // plain ones don't count
        Assert.Null(MarketPrice.Floor("EXP bonusu +10", [("EXP bonusu +12", plain), ("Zeka +2", plain)]));
        Assert.Null(MarketPrice.Floor("EXP bonusu +10", [("EXP bonusu +8", [(1_000_000, "a"), (900_000, "a"), (1_000_000, "b")])]));
    }

    [Fact]
    public void Another_servers_prices_never_go_into_this_ones_list()
    {
        string root = Path.Combine(Path.GetTempPath(), "sekobot-sunucu-" + Guid.NewGuid().ToString("N"));
        try
        {
            string one = MarketServers.FolderOf(root, "Tuva"), two = MarketServers.FolderOf(root, "Yakamoz");
            Assert.NotEqual(one, two);
            Book(Shop(1, "a", ("Kılıç+9", 2_000_000, ""))).Save(one);
            Book(Shop(1, "b", ("Kılıç+9", 9_000_000, ""))).Save(two);
            Assert.Equal(2_000_000, MarketBook.Load(one, "shop").Stats().Single().Average);
            Assert.Equal(9_000_000, MarketBook.Load(two, "shop").Stats().Single().Average);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Old_histories_by_kinds_alone_are_left_out_and_lone_bonused_items_arent_kept()
    {
        string folder = Path.Combine(Path.GetTempPath(), "sekobot-gecmis-" + Guid.NewGuid().ToString("N"));
        try
        {
            ItemStats S(string name, int sellers) => new(name, sellers, sellers, sellers, 1, "x", 1, 5, 5, 5, Sellers: sellers);
            var history = new MarketHistory();
            history.Record([S("Kılıç+9", 1), S("Kılıç+9 ✦ EXP bonusu", 4), S("Kılıç+9 ✦ EXP bonusu +10", 4), S("Kılıç+9 ✦ EXP bonusu +15", 1)], DateTime.Now);
            history.Save(folder, "shop");
            var back = MarketHistory.Load(folder, "shop");
            Assert.Equal(2, back.Items);
            Assert.Single(back.Of("Kılıç+9 ✦ EXP bonusu +10"));
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }
    }
}
