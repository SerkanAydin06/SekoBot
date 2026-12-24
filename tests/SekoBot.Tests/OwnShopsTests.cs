using SekoBot.Bot;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

public class OwnShopsTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 12, 0, 0);

    private static MarketListing Sale(string owner, string name, double price, int count = 1, string bonuses = "") =>
        new(name, count, (long)(price * count), price, bonuses, owner.Length, owner, 0, 0, Now);

    [Fact]
    public void My_items_are_measured_against_the_others_selling_the_very_same()
    {
        var rows = OwnShops.Of([Sale("Ali", "Kılıç+4", 1000), Sale("Ali", "Kutsama", 500, 3), Sale("Ali", "Yay+1", 50), Sale("Ali", "Kılıç+4", 200, bonuses: "Zeka +10"),
            Sale("Veli", "Kılıç+4", 900), Sale("Can", "Kılıç+4", 800), Sale("Can", "Kutsama", 600)], new Dictionary<string, ItemStats>(), o => o == "Ali");
        Assert.Equal(4, rows.Count);
        Assert.Equal(("Kılıç+4", 2, 800.0, "Can", 799.0), (rows[0].Sale.Name, rows[0].Cheaper, rows[0].Rival, rows[0].RivalSeller, rows[0].Advice));
        Assert.Equal((0, 600.0, 0.0), (rows[1].Cheaper, rows[1].Rival, rows[1].Advice));
        Assert.All(rows.Skip(2), r => Assert.Equal(0, r.Rival)); // nobody else has it with those bonuses
    }

    [Fact]
    public void What_sold_from_my_shop_is_told_once_and_a_shop_gone_only_when_it_stays_gone()
    {
        var book = new MarketBook("shop") { Own = o => o == "Ali", Sales = new MarketSales() };
        ShopItem Item(int slot, long price) => new(slot, 19, 1, price, []);
        OpenShop Shop(string owner, int id, params ShopItem[] items) => new(id, owner, 30, "", items);
        book.SetAllShops([new MarketShop(1, 0, 0, null), new MarketShop(2, 0, 0, null)]);
        book.Add(Shop("Ali", 1, Item(1, 100), Item(2, 200)), Now);
        book.Add(Shop("Veli", 2, Item(1, 100), Item(2, 200)), Now);
        book.Add(Shop("Ali", 1, Item(1, 100)), Now.AddMinutes(20));
        book.Add(Shop("Veli", 2, Item(1, 100)), Now.AddMinutes(20));
        var (sold, _) = book.TakeOwnNews(DateTime.Now, TimeSpan.Zero);
        var one = Assert.Single(sold);
        Assert.Equal(("Ali", 200.0, 1), (one.Owner, one.Sold[0].Price, one.Left));
        Assert.Contains("Dükkânından satıldı (Ali)", OwnShops.Tell(one.Owner, one.Sold, one.Left));
        Assert.Empty(book.TakeOwnNews(DateTime.Now, TimeSpan.Zero).Sold);

        book.SetAllShops([new MarketShop(2, 0, 0, null)]);
        Assert.Empty(book.TakeOwnNews(DateTime.Now, TimeSpan.FromMinutes(2)).Gone);
        book.SetAllShops([new MarketShop(1, 0, 0, null), new MarketShop(2, 0, 0, null)]);       // only missed for a moment
        Assert.Empty(book.TakeOwnNews(DateTime.Now.AddMinutes(5), TimeSpan.FromMinutes(2)).Gone);
        book.Add(Shop("Ali", 1, Item(1, 100)), Now.AddMinutes(40));
        book.SetAllShops([new MarketShop(2, 0, 0, null)]);
        Assert.Equal("Ali", Assert.Single(book.TakeOwnNews(DateTime.Now.AddMinutes(5), TimeSpan.FromMinutes(2)).Gone).Owner);
        Assert.Empty(book.TakeOwnNews(DateTime.Now.AddMinutes(9), TimeSpan.FromMinutes(2)).Gone);
    }
}
