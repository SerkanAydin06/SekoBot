using SekoBot.Bot;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

public class ItemSearchTests
{
    private static MarketListing Sale(string name, double price, string bonuses = "") => new(name, 1, (long)price, price, bonuses, 1, "Satici", 0, 0, DateTime.Now);
    private static readonly ItemSearch Search = new([
        Sale("Dolunay Kılıcı+8", 6_500_000), Sale("Dolunay Kılıcı+8", 2_000_000), Sale("Dolunay Kılıcı+7", 900_000), Sale("Kumtaşı", 10), Sale("Dolunay Kılıcı+0", 40_000, "Saldırı değeri +8"),
        Sale("Yaşam Taşı+4", 5_000_000), Sale("İnci Küpe+4", 82_000_000, "Max. HP +1500, EXP +6")]);
    private static string[] Names(string typed) => [.. Search.Find(typed).Shown.Select(s => $"{s.Name} {s.UnitPrice:0}")];

    [Fact]
    public void Words_without_the_Turkish_signs_cheapest_first()
    {
        Assert.Equal(["Dolunay Kılıcı+8 2000000", "Dolunay Kılıcı+8 6500000"], Names("DOLUNAY kilic +8"));
        Assert.Equal(["Yaşam Taşı+4 5000000"], Names("taş"));
        Assert.Equal(["İnci Küpe+4 82000000"], Names("küpe max hp"));
        Assert.Empty(Names(""));
    }

    [Fact]
    public void A_slip_is_forgiven_and_a_price_limits()
    {
        Assert.Equal(4, Names("dolnuay").Length);
        Assert.Equal(["Dolunay Kılıcı+0 40000", "Dolunay Kılıcı+7 900000", "Dolunay Kılıcı+8 2000000"], Names("dolunay <5m"));
        Assert.Equal(["Dolunay Kılıcı+0 40000", "Dolunay Kılıcı+7 900000"], Names("dolunay 1m altı"));
        Assert.Equal(["Dolunay Kılıcı+8 6500000"], Names("dolunay >5m"));
    }

    [Fact]
    public void A_shop_that_never_changes_is_read_more_seldom()
    {
        var hour = TimeSpan.FromHours(1);
        var book = new MarketBook("shop") { Own = _ => false };
        var t = new DateTime(2026, 12, 24, 10, 0, 0);
        OpenShop Shop(long price) => new(1, "Ali", 40, "", [new ShopItem(1, 30277, 1, price, [])]);
        book.Add(Shop(100), t);
        Assert.Equal(hour, book.Holds(1, hour));
        book.Add(Shop(100), t.AddMinutes(1)); // opened twice in a row: says nothing
        Assert.Equal(hour, book.Holds(1, hour));
        for (int i = 1; i <= 6; i++)
            book.Add(Shop(100), t.AddHours(i));
        Assert.Equal(4 * hour, book.Holds(1, hour));
        Assert.Equal(t.AddHours(10), book.DueAt(hour, 25));
        Assert.Equal(4 * hour, MarketBook.FromJson(book.ToJson())!.Holds(1, hour)); // kept
        book.Add(Shop(90), t.AddHours(8));
        Assert.Equal(hour, book.Holds(1, hour)); // a change: watched closely again
    }
}
