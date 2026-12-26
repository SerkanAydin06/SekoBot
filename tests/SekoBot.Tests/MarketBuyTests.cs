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
        Assert.True(MarketBook.AsksToBuy(asked));
        Assert.False(MarketBook.AsksToBuy("su perisi +9 nesnesini yere atmak istiyormusun?"));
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

    [Fact]
    public void TheUsersOwnShopsAreNeitherFoundNorBoughtFrom()
    {
        ItemBook.Learn(new ItemInfo(990019, "Deneme Çorabı", "", "", 0));
        var want = new MarketWant { Name = "Deneme Çorabı", MaxPrice = 5_000, BuyMost = 10 };
        var book = new MarketBook("shop") { Wanted = [want], Own = o => o == "Benim" };
        var mine = new OpenShop(1, "Benim", 22, "", [new ShopItem(1, 990019, 1, 1_000, [])]);
        var other = new OpenShop(2, "Ali", 40, "", [new ShopItem(1, 990019, 1, 4_000, [])]);
        book.Add(mine, DateTime.Now);
        book.Add(other, DateTime.Now);
        Assert.Empty(book.WantedIn(mine));
        Assert.Empty(book.BuyableIn(mine));
        Assert.Single(book.BuyableIn(other));
        Assert.Equal(2, Assert.Single(book.BuyTargets(new HashSet<int> { 1, 2 })).Id);
        Assert.Equal("Ali", book.Cheapest(want)!.Owner);
        Assert.Equal("Ali", Assert.Single(book.Stats()).MinSeller);
        Assert.Equal(2, book.Shops); // still in the list
    }

    [Fact]
    public void OwnCharactersGoRoundThroughThePool()
    {
        string file = Path.Combine(Path.GetTempPath(), "sekobot-own-" + Guid.NewGuid().ToString("N"), OwnCharacters.FileName);
        try
        {
            Assert.Empty(OwnCharacters.Read(file)!);
            Assert.True(OwnCharacters.AddTo(file, "Bir"));
            Assert.False(OwnCharacters.AddTo(file, "Bir"));
            Assert.Equal(["Bir"], OwnCharacters.Read(file)!);
            // Two computers that each know their own character: both known after the pool's merge.
            Assert.Equal(SekoBot.Pool.PoolKind.Json, SekoBot.Pool.PoolFiles.RuleOf(OwnCharacters.FileName)?.Kind);
            File.WriteAllBytes(file, SekoBot.Pool.PoolMerge.Merge(null, File.ReadAllBytes(file), "[\"İki\"]"u8.ToArray())!);
            Assert.True(OwnCharacters.Read(file)!.SetEquals(["Bir", "İki"]));
        }
        finally { Directory.Delete(Path.GetDirectoryName(file)!, recursive: true); }
    }

    [Fact]
    public void ShopsWithSomethingToBuyAreGoneToFirst()
    {
        ItemBook.Learn(new ItemInfo(990018, "Deneme Kartopu", "", "", 0));
        var want = new MarketWant { Name = "Deneme Kartopu", MaxPrice = 5_000, BuyMost = 10 };
        var book = new MarketBook("shop") { Wanted = [want] };
        book.Add(new OpenShop(1, "Ali", 40, "", [new ShopItem(3, 990018, 2, 8_000, [])]), DateTime.Now);   // 4.000 each
        book.Add(new OpenShop(2, "Veli", 40, "", [new ShopItem(3, 990018, 1, 9_000, [])]), DateTime.Now);  // too dear
        book.Add(new OpenShop(3, "Can", 40, "", [new ShopItem(5, 990018, 1, 1_000, [])]), DateTime.Now);   // gone from the market
        var targets = book.BuyTargets(new HashSet<int> { 1, 2 });
        var target = Assert.Single(targets);
        Assert.Equal(1, target.Id);
        // Read again: the stack is gone (sold), something else came.
        var again = new OpenShop(1, "Ali", 40, "", [new ShopItem(4, 990018, 1, 4_500, [])]);
        Assert.Single(MarketBook.Missing(target.Items, again));
        Assert.Empty(MarketBook.Missing(target.Items, new OpenShop(1, "Ali", 40, "", [new ShopItem(7, 990018, 2, 8_000, [])])));
        // Bought by us: not looked for there again.
        book.Bought(1, new ShopItem(3, 990018, 2, 8_000, []), DateTime.Now);
        Assert.Empty(book.BuyTargets(new HashSet<int> { 1, 2 }));
        book.Bought(1, new ShopItem(3, 990018, 2, 8_000, []), DateTime.Now); // not there any more: nothing happens
        // Nothing left to buy: no shop to go to.
        book.Add(new OpenShop(1, "Ali", 40, "", [new ShopItem(3, 990018, 2, 8_000, [])]), DateTime.Now);
        Assert.Single(book.BuyTargets(new HashSet<int> { 1, 2 }));
        want.Bought = 10;
        Assert.Empty(book.BuyTargets(new HashSet<int> { 1, 2 }));
    }
}
