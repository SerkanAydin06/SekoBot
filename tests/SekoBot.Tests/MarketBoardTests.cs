using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The market watch's status: the round's pace, the wanted items against the market, the prices moving.</summary>
public class MarketBoardTests
{
    private static MarketListing Sale(string name, double price, string owner) =>
        new(name, 1, (long)price, price, "", 1, owner, 0, 0, DateTime.Now, 1);

    [Fact]
    public void The_pace_and_the_time_left_wait_for_a_few_shops()
    {
        Assert.Equal(0, MarketBoard.Pace(2, TimeSpan.FromMinutes(5)));
        Assert.Equal(0, MarketBoard.Pace(20, TimeSpan.FromSeconds(30)));
        double pace = MarketBoard.Pace(30, TimeSpan.FromMinutes(3));
        Assert.Equal(10, pace);
        Assert.Equal(TimeSpan.FromMinutes(12), MarketBoard.Eta(120, pace));
        Assert.Null(MarketBoard.Eta(0, pace));
    }

    [Fact]
    public void Wanted_items_for_sale_at_their_price_come_first()
    {
        var wants = MarketBoard.Wants(
            [new MarketWant { Name = "Kavrama Taşı", MaxPrice = 300_000 }, new MarketWant { Name = "Zehir Kılıcı", MaxPrice = 5_000_000 },
             new MarketWant { Name = "Işınlama Yüzüğü", MaxPrice = 0 }, new MarketWant { Name = "  " }],
            want => want.Name switch
            {
                "Kavrama Taşı" => Sale(want.Name, 336_000, "Veli"),
                "Zehir Kılıcı" => Sale(want.Name, 4_500_000, "Ahmet"),
                _ => null,
            });
        Assert.Equal(["Zehir Kılıcı", "Kavrama Taşı", "Işınlama Yüzüğü"], wants.Select(w => w.Name));
        Assert.True(wants[0].Hit);
        Assert.Equal(0.12, wants[1].Over!.Value, 3);
        Assert.False(wants[2].Hit);
    }

    [Fact]
    public void Prices_moving_little_or_sold_rarely_are_left_out()
    {
        ItemStats Item(string name, int listings) => new(name, 1, listings, listings, 100, "", 1, 100, 100, 100, Sellers: listings);
        var trends = new Dictionary<string, double?> { ["A"] = -0.30, ["B"] = -0.02, ["C"] = 0.25, ["D"] = -0.5, ["E"] = 0.10 };
        var (down, up) = MarketBoard.Movers([Item("A", 5), Item("B", 9), Item("C", 4), Item("D", 1), Item("E", 3)], n => trends[n]);
        Assert.Equal(["A"], down.Select(m => m.Name));
        Assert.Equal(["C", "E"], up.Select(m => m.Name));
    }

    [Fact]
    public void A_find_is_told_in_a_few_words()
    {
        Assert.Equal("Mavi Çelik Zırh +7 · 1,2 milyon · %40 · Ali",
            MarketBoard.FindShort("💎 Kelepir: Mavi Çelik Zırh +7 — tanesi 1,2 milyon yang (ortalama 2 milyon, %40 ucuz), satıcı Ali."));
        Assert.Equal("Zehir Kılıcı · 4,5 milyon · Ahmet", MarketBoard.FindShort("🎯 Pazarda bulundu: Zehir Kılıcı — tanesi 4,5 milyon yang, satıcı Ahmet."));
        Assert.Equal("4,5m", MarketBoard.Short(4_500_000));
    }

    [Fact]
    public void A_find_is_told_in_its_parts()
    {
        var d = MarketBoard.DealOf("💎 Kelepir: Dolunay Kılıcı+0 (Ortalama zarar -5, Beceri hasarı +9) — tanesi 50.000 yang (daha zayıf efsunluları 105.000, 3 satıcıya göre, %52 ucuz), satıcı MiSLi.")!;
        Assert.Equal(("Dolunay Kılıcı+0", "Ortalama zarar -5, Beceri hasarı +9", "50.000", "105.000", "%52", "", "MiSLi", true, false),
            (d.Name, d.Bonuses, d.Price, d.Usual, d.Off, d.Count, d.Seller, d.Poorer, d.Wanted));
        var p = MarketBoard.DealOf("💎 Kelepir: Kırmızı İksir(K) — tanesi 450 yang (piyasa 1.000, 12 satıcıya göre, %55 ucuz), 200 adet, satıcı Ali.")!;
        Assert.Equal(("Kırmızı İksir(K)", "", "200", "Ali"), (p.Name, p.Bonuses, p.Count, p.Seller));
        var w = MarketBoard.DealOf("🎯 Pazarda bulundu: Zehir Kılıcı — tanesi 4,5 milyon yang, satıcı Ahmet.")!;
        Assert.True(w.Wanted);
        Assert.Equal(("Zehir Kılıcı", "4,5 milyon", "Ahmet"), (w.Name, w.Price, w.Seller));
        Assert.Null(MarketBoard.DealOf("bir şey"));
    }

    [Fact]
    public void A_shops_deals_are_one_find_each()
    {
        var each = MarketBoard.EachFind("💎 Ali dükkanında 2 kelepir: • Kurt Postu — tanesi 20.000 yang (piyasa 50.000, 33 satıcıya göre, %60 ucuz), 5 adet • Yılan Derisi — tanesi 30.000 yang (piyasa 100.000, 45 satıcıya göre, %70 ucuz)").ToList();
        Assert.Equal(["Kurt Postu · 20.000 · %60 · Ali", "Yılan Derisi · 30.000 · %70 · Ali"], each.Select(MarketBoard.FindShort));
        Assert.Equal(("Kurt Postu · Ali", "20.000 · %60"), MarketBoard.FindRow(each[0]));
        Assert.Equal(("Zehir Kılıcı · Ahmet", "4,5 milyon"), MarketBoard.FindRow("🎯 Pazarda bulundu: Zehir Kılıcı — tanesi 4,5 milyon yang, satıcı Ahmet."));
        Assert.Equal(["🎯 Pazarda bulundu: Zehir Kılıcı — tanesi 4,5 milyon yang, satıcı Ahmet."], MarketBoard.EachFind("🎯 Pazarda bulundu: Zehir Kılıcı — tanesi 4,5 milyon yang, satıcı Ahmet."));
    }

    [Fact]
    public void Sellers_who_dont_agree_on_a_price_make_no_move()
    {
        // 2026-12-21: Görev Kitabı(Uzman) at 5.000 / 200.000 / 10 million / 30 million: "20 million, up 7.900 %".
        var price = MarketPrice.Of([(5_000, "a"), (200_000, "b"), (10_008_888, "c"), (30_000_000, "d")])!;
        Assert.Equal(2, price.Agree);
        ItemStats Book(int agree) => new("Görev Kitabı(Uzman)", 4, 4, 4, 5_000, "a", 1, price.Market, 10_008_888, 30_000_000,
            Sellers: 4, Agree: agree);
        Assert.False(Book(price.Agree).Agreed);
        Assert.Empty(MarketBoard.Movers([Book(price.Agree)], _ => 79.0).Up);
        Assert.Single(MarketBoard.Movers([Book(3)], _ => 79.0).Up);
        Assert.True(Book(0).Agreed); // an older saved list: as before
    }
}
