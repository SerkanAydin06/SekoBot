using SekoBot.Bot;
using SekoBot.Memory;
using Xunit;
using SekoBot.UI;

namespace SekoBot.Tests;

public class MarketSalesTests
{
    private static readonly DateTime Then = new(2026, 12, 18, 18, 0, 0);

    private static MarketBook.Item I(string name, long price, int count = 1, string bonuses = "") =>
        new() { Name = name, Price = price, Count = count, Bonuses = bonuses };

    private static MarketBook.Shop Shop(params MarketBook.Item[] items) => new() { Id = 1, Owner = "Ali", Seen = Then, Items = [.. items] };

    [Fact]
    public void A_shop_read_again_tells_what_sold_and_which_prices_changed()
    {
        var before = Shop(I("Kılıç+5", 100_000), I("Kalkan+3", 50_000), I("Mavi İksir", 9_000, 100), I("Kolye+0", 20_000), I("Kolye+0", 30_000));
        var sales = MarketSales.Compare(before, "Ali", [I("Kalkan+3", 40_000), I("Mavi İksir", 3_600, 40), I("Kolye+0", 30_000)], Then.AddHours(1));
        Assert.Contains(sales, s => s.Kind == MarketSale.Sold && s.Name == "Kılıç+5" && s.Price == 100_000 && s.Count == 1);
        Assert.Contains(sales, s => s.Kind == MarketSale.Down && s.Name == "Kalkan+3" && s.Price == 40_000 && s.Old == 50_000);
        Assert.Contains(sales, s => s.Kind == MarketSale.Sold && s.Name == "Mavi İksir" && s.Price == 90 && s.Count == 60);
        Assert.Contains(sales, s => s.Kind == MarketSale.Sold && s.Name == "Kolye+0" && s.Price == 20_000);
        Assert.Equal(4, sales.Count);
    }

    [Fact]
    public void An_emptied_shop_another_seller_or_an_old_reading_say_nothing()
    {
        var before = Shop(I("Kılıç+5", 100_000));
        Assert.Empty(MarketSales.Compare(before, "Ali", [], Then.AddHours(1)));
        Assert.Empty(MarketSales.Compare(before, "Veli", [I("Kalkan+3", 1)], Then.AddHours(1)));
        Assert.Empty(MarketSales.Compare(before, "Ali", [I("Kalkan+3", 1)], Then.AddDays(2)));
    }

    [Fact]
    public void A_book_finds_sales_on_reading_a_shop_again_and_keeps_them()
    {
        var book = new MarketBook("shop") { Sales = new MarketSales() };
        book.Add(new OpenShop(1, "Ali", 40, "", [new ShopItem(1, 299, 1, 100_000, []), new ShopItem(2, 11299, 1, 50_000, [])]), Then);
        book.Add(new OpenShop(1, "Ali", 40, "", [new ShopItem(2, 11299, 1, 50_000, [])]), Then.AddMinutes(90));
        var sold = Assert.Single(book.Sales.All());
        Assert.Equal(MarketSale.Sold, sold.Kind);
        Assert.Equal(100_000, sold.Price);
        string folder = Path.Combine(Path.GetTempPath(), "satis-" + Guid.NewGuid().ToString("N"));
        try
        {
            book.Sales.Save(folder, "shop", Then.AddHours(2));
            book.Sales.Save(folder, "shop", Then.AddHours(2));
            Assert.Single(MarketSales.Load(folder, "shop").All());
            Assert.Empty(MarketSales.Load(folder, "shop").SoldSince(Then.AddDays(20)));
            var item = Assert.Single(MarketSales.Load(folder, "shop").SoldSince(Then.AddHours(3)));
            Assert.Equal(100_000, item.Price);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static ItemStats Stat(string name, double average, int sellers = 5) =>
        new(name, sellers, sellers, sellers, average, "", 0, average, average, average, Sellers: sellers);

    [Fact]
    public void Cheap_sellers_and_the_bag_are_priced_by_the_market()
    {
        var stats = new Dictionary<string, ItemStats>(MarketBook.NameComparer) { ["Kılıç+5"] = Stat("Kılıç+5", 100_000), ["Mavi İksir"] = Stat("Mavi İksir", 90) };
        var shops = new List<(string, int, List<MarketBook.Item>)>
        {
            ("Ucuzcu", 50, [I("Kılıç+5", 60_000), I("Mavi İksir", 9_000, 100)]),
            ("Normal", 40, [I("Kılıç+5", 100_000)]),
        };
        var sellers = MarketBoard.SellersOf(shops, stats, new Dictionary<string, (int, int, int)> { ["Normal"] = (2, 0, 1) });
        Assert.Equal("Ucuzcu", sellers[0].Owner);
        Assert.Equal((1, 2), (sellers[0].Cheap, sellers[0].Items));
        Assert.Equal(0.4, sellers[0].Off, 3);
        Assert.Equal(2, sellers[1].Downs);

        var bag = MarketBoard.BagOf([("Mavi İksir", "", 150), ("Mavi İksir", "", 50), ("Kılıç+5", "", 1), ("Taş", "", 1)], stats,
            (name, _) => name == "Kılıç+5" ? (60_000, "Ucuzcu") : null);
        Assert.Equal(["Kılıç+5", "Mavi İksir", "Taş"], bag.Select(b => b.Name));
        Assert.Equal(200, bag[1].Count);
        Assert.Equal(18_000, bag[1].Worth);
        Assert.Equal(59_999, bag[0].Suggest);
        Assert.Null(bag[2].Price);
    }

    [Fact]
    public void BookWithoutItsSkillIsNoSale()
    {
        var t = new DateTime(2026, 12, 18, 20, 0, 0);
        var before = new MarketBook.Shop { Owner = "A", Seen = t, Items = [new MarketBook.Item { Name = "Beceri Kitabı", Price = 50000, Count = 1 }] };
        var now = new List<MarketBook.Item> { new() { Name = "Beceri Kitabı: Hava kılıcı", Price = 50000, Count = 1 } };
        Assert.Empty(MarketSales.Compare(before, "A", now, t.AddMinutes(30)));
    }
}
