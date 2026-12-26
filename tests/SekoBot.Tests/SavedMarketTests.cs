using SekoBot.Bot;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

[Collection("AllLogs")]
public sealed class SavedMarketTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("pazar").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private static MarketBook.Shop Shop(int id, DateTime seen, int price) =>
        new() { Id = id, Owner = "Veli", X = 1000 * id, Y = 2000, Seen = seen, First = seen, Items = [new() { Name = "İnci", Vnum = 5, Count = 1, Price = price }] };

    private void Write(DateTime written, params MarketBook.Shop[] shops)
    {
        var book = new MarketBook("shop") { Own = _ => false };
        book.SetAllShops([.. shops.Select(s => new MarketShop(s.Id, s.X, s.Y, null))]);
        foreach (var s in shops)
            Assert.True(book.TakeReading(s, (DateTime.Now - s.Seen).TotalSeconds, DateTime.Now));
        string file = MarketBook.Stem(_folder, "shop") + ".json";
        File.WriteAllText(file, book.ToJson());
        File.SetLastWriteTime(file, written);
    }

    private static double Price(SavedMarket m, int id) => m.Book!.Reading(id)!.Items[0].Price;

    [Fact]
    public void The_finds_card_written_last_is_not_taken_for_the_list()
    {
        var now = DateTime.Now;
        Assert.Null(BotEngine.LatestMarketMap(_folder));
        Write(now.AddMinutes(-5), Shop(1, now.AddMinutes(-9), 100));
        foreach (string beside in new[] { "pazar-firsatlar-shop.json", "pazar-gecmis-shop.json", "pazar-satislar-shop.json" })
            File.WriteAllText(Path.Combine(_folder, beside), "{}");
        Assert.Equal("shop", BotEngine.LatestMarketMap(_folder));
        using var saved = new SavedMarket(() => _folder);
        saved.Read();
        Assert.Equal(1, saved.Book!.Shops);
    }

    [Fact]
    public void Readings_heard_and_later_lists_come_in_while_it_is_shown()
    {
        var now = DateTime.Now;
        using var saved = new SavedMarket(() => _folder);
        saved.Read();
        Assert.Null(saved.Book);
        Assert.False(saved.Waiting());
        Write(now.AddMinutes(-5), Shop(1, now.AddMinutes(-9), 100), Shop(2, now.AddMinutes(-9), 100));
        Assert.True(saved.Waiting());
        saved.Read();
        Assert.False(saved.Waiting());
        var before = saved.Book!.Updated;
        MarketTogether.Heard(new(MarketTogether.Key(_folder, "shop"), 0, [new(2, Shop(1, now, 250))]), DateTime.UtcNow);
        MarketTogether.Heard(new("başka|shop", 0, [new(2, Shop(2, now, 250))]), DateTime.UtcNow);
        Assert.Equal(250, Price(saved, 1));
        Assert.Equal(100, Price(saved, 2));
        Assert.NotEqual(before, saved.Book.Updated);

        // The pool's next list: older for shop 1 than what was heard, later for a new shop 3; shop 2 closed.
        Write(now, Shop(1, now.AddMinutes(-4), 200), Shop(3, now.AddMinutes(-1), 300));
        Assert.True(saved.Waiting());
        saved.Read();
        Assert.Equal(250, Price(saved, 1));
        Assert.Equal(300, Price(saved, 3));
        Assert.False(saved.Book!.Has(2));
    }
}
