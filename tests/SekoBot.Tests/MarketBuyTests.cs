using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

public class MarketBuyTests
{
    [Fact]
    public void TheQuestionHasToBeThatPrice()
    {
        const string asked = "Örümcek Mızrağı+5 Eşyasını 500.000 Yang karşılığında satın almak ister misin?";
        Assert.True(MarketBook.AsksToBuy(asked, 500_000));
        Assert.False(MarketBook.AsksToBuy(asked, 50_000));            // "500.000" isn't "50.000"
        Assert.False(MarketBook.AsksToBuy(asked, 1_500_000));
        Assert.False(MarketBook.AsksToBuy("su perisi +9 nesnesini yere atmak istiyormusun?", 500_000));
        Assert.True(MarketBook.AsksToBuy("Kartopu Eşyasını 1.200 Yang karşılığında satın almak ister misin?", 1_200));
    }

    [Fact]
    public void OnlyWhatIsLeftToBuyAtItsPrice()
    {
        ItemBook.Learn(new ItemInfo(990016, "Deneme Hamuru", "", "", 0));
        ItemBook.Learn(new ItemInfo(990017, "Deneme Taşı", "", "", 0));
        var want = new MarketWant { Name = "Deneme Hamuru", MaxPrice = 10_000, BuyMost = 5, Bought = 1 };
        var told = new MarketWant { Name = "Deneme Taşı", MaxPrice = 10_000 };
        var book = new MarketBook("shop") { Wanted = [want, told] };
        var shop = new OpenShop(1, "Ali", 40, "", [
            new ShopItem(1, 990016, 1, 12_000, []),     // dearer than asked
            new ShopItem(2, 990016, 3, 27_000, []),     // 9.000 each, 3 ≤ 4 left
            new ShopItem(3, 990016, 10, 50_000, []),    // 5.000 each but 10 > 4 left
            new ShopItem(4, 990016, 1, 8_000, []),
            new ShopItem(5, 990017, 1, 1_000, []),      // only told about
        ]);
        var buy = book.BuyableIn(shop);
        Assert.Equal([4, 2], buy.Select(b => b.Item.Slot));
        Assert.Equal(4, want.BuyLeft);
        Assert.Equal(" · otomatik al 1/5", want.BuyLabel());
        Assert.Equal(0, told.BuyLeft);
        Assert.Equal(0, new MarketWant { Name = "x", BuyMost = 3 }.BuyLeft); // no price: never bought by itself
    }
}
