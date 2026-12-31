using SekoBot.Bot;
using SekoBot.Config;
using Xunit;

namespace SekoBot.Tests;

/// <summary>What is stored survives a file another program holds.</summary>
public sealed class SafeFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("dosya").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private static FileStream Held(string file) => new(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    [Fact]
    public async Task A_file_held_for_a_moment_is_waited_for()
    {
        string file = Path.Combine(_folder, "a.json");
        File.WriteAllText(file, "eski");
        var held = Held(file);
        var read = Task.Run(() => Trouble.ReadPatiently(file, 50));
        await Task.Delay(250);
        held.Dispose();
        Assert.Equal("eski", await read);
        Assert.Throws<FileNotFoundException>(() => Trouble.ReadPatiently(Path.Combine(_folder, "yok.json")));
    }

    [Fact]
    public void Accounts_that_could_not_be_read_are_not_written_over()
    {
        string file = Path.Combine(_folder, "hesaplar.json");
        var first = AccountBook.Load(file);
        first.Accounts.Add(new() { Name = "ali" });
        first.Chosen = "ali";
        first.Save();
        AccountBook book;
        using (Held(file))
        {
            book = AccountBook.Load(file);
            Assert.Empty(book.Accounts);
            Assert.ThrowsAny<IOException>(book.Save);
        }
        book.Accounts.Add(new() { Name = "veli" });
        book.Save();
        var now = AccountBook.Load(file);
        Assert.Equal(["ali", "veli"], now.Accounts.Select(a => a.Name).Order());
        Assert.Equal("ali", now.Chosen);
    }

    [Fact]
    public void A_market_list_that_could_not_be_read_is_taken_in_before_it_is_saved()
    {
        var now = DateTime.Now;
        var shop = new MarketBook.Shop { Id = 1, Owner = "Veli", X = 1, Y = 2, Seen = now, First = now, Items = [new() { Name = "İnci", Vnum = 5, Count = 1, Price = 100 }] };
        var book = new MarketBook("shop") { Own = _ => false };
        book.SetAllShops([new(1, 1, 2, null)]);
        Assert.True(book.TakeReading(shop, 1, now));
        string file = MarketBook.Stem(_folder, "shop") + ".json";
        File.WriteAllText(file, book.ToJson());
        MarketBook unread;
        using (Held(file))
            unread = MarketBook.Load(_folder, "shop");
        Assert.Equal(0, unread.Shops);
        unread.Save(_folder, "[]", false, out _);
        Assert.Equal(1, MarketBook.Load(_folder, "shop").Shops);
    }
}
