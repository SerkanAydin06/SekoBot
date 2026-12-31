using SekoBot.Bot;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

[Collection("AllLogs")]
public class MarketTogetherTests
{
    private static readonly DateTime T = new(2026, 12, 25, 12, 0, 0);

    private static MarketBook Book()
    {
        var book = new MarketBook("shop") { Own = _ => false };
        book.SetAllShops([new MarketShop(1, 1000, 2000, null), new MarketShop(2, 5000, 2000, null)]);
        return book;
    }

    private static MarketBook.Shop Shop(int id, DateTime seen, double x = 1000) =>
        new() { Id = id, Owner = "Veli", X = x, Y = 2000, Seen = seen, First = seen.AddHours(-1), Items = [new() { Name = "İnci", Vnum = 5, Count = 1, Price = 100 }] };

    [Fact]
    public void Another_bots_later_reading_is_kept_with_this_computers_clock()
    {
        var book = Book();
        // Its clock is two hours behind; it read the shop 10 s ago.
        Assert.True(book.TakeReading(Shop(1, T.AddHours(-2)), 10, T));
        var kept = book.Reading(1)!;
        Assert.Equal(T.AddSeconds(-10), kept.Seen);
        Assert.Equal(T.AddSeconds(-10).AddHours(-1), kept.First);
        Assert.True(book.Fresh(1, TimeSpan.FromMinutes(5), T));
        Assert.False(book.TakeReading(Shop(1, T), 60, T)); // older than ours
        Assert.False(book.TakeReading(Shop(2, T), 1, T)); // that number is another shop here
        Assert.False(book.TakeReading(Shop(3, T), 1, T)); // no such shop here
    }

    [Fact]
    public void Where_the_market_is_only_looked_at_a_new_shop_comes_in_and_a_closed_one_does_not()
    {
        var book = Book();
        Assert.True(book.TakeReading(Shop(1, T), 10, T));
        book = MarketBook.FromJson(book.ToJson())!; // as read from its file
        Assert.False(book.TakeReading(Shop(3, T), 60, T, T.AddSeconds(-30))); // read before the list was made, not in it: closed since
        Assert.True(book.TakeReading(Shop(3, T), 5, T, T.AddSeconds(-30))); // read after: opened since
        Assert.NotNull(book.Reading(3));
        Assert.False(book.Changed); // the bot that read it saves it
    }

    [Fact]
    public void What_was_heard_is_kept_for_a_list_opened_later()
    {
        MarketTogether.Forget();
        MarketTogether.Heard(new("s|shop", 0, [new(10, Shop(1, T))]), T);
        MarketTogether.Heard(new("s|shop", 0, [new(300, Shop(1, T, 5000))]), T); // an older reading told late
        MarketTogether.Heard(new("b|shop", 0, [new(10, Shop(2, T))]), T);
        var kept = Assert.Single(MarketTogether.Lately("s|shop", T.AddSeconds(20)));
        Assert.Equal((30.0, 1, 1000.0), (kept.Age, kept.Shop.Id, kept.Shop.X));
        Assert.Equal("İnci", kept.Shop.Items[0].Name);
        Assert.Empty(MarketTogether.Lately("s|shop", T.AddHours(1)));
        MarketTogether.Heard(new("b|shop", 0, [new(0, Shop(2, T))]), T.AddHours(2));
        Assert.Single(MarketTogether.Lately("b|shop", T.AddHours(2)));
        MarketTogether.Forget();
    }

    [Fact]
    public void A_shop_another_goes_to_is_left_to_it_but_not_our_own()
    {
        MarketTogether.Forget();
        MarketTogether.Heard(new("s|shop", 7, []), T);
        Assert.True(MarketTogether.Left("s|shop", 7, T.AddSeconds(5)));
        Assert.False(MarketTogether.Left("s|shop", 8, T));
        Assert.False(MarketTogether.Left("b|shop", 7, T));
        Assert.False(MarketTogether.Left("s|shop", 7, T.AddSeconds(40)));
        MarketTogether.Goes("s|shop", 7, T);
        Assert.False(MarketTogether.Left("s|shop", 7, T.AddSeconds(5)));
        MarketTogether.Forget();
    }

    [Fact]
    public void What_is_told_goes_out_once_and_comes_through_the_line()
    {
        MarketTogether.Forget();
        MarketTogether.Goes("s|shop", 7, T);
        MarketTogether.Goes("s|shop", 7, T.AddSeconds(2)); // told already
        MarketTogether.Read("s|shop", Shop(1, T));
        MarketTogether.Told("s|shop", "1|İnci|100");
        var said = MarketTogether.Take(T.AddSeconds(4))!;
        Assert.Equal(["1|İnci|100"], said.Told!);
        Assert.Equal((7, 4.0), (said.Going, Assert.Single(said.Shops).Age));
        Assert.Null(MarketTogether.Take(T));
        var back = System.Text.Json.JsonSerializer.Deserialize<MarketTogether.Said>(System.Text.Json.JsonSerializer.Serialize(said))!;
        Assert.True(Book().TakeReading(back.Shops[0].Shop, back.Shops[0].Age, T));
        Assert.Equal("İnci", back.Shops[0].Shop.Items[0].Name);
        MarketTogether.Forget();
    }
}
