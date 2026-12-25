using SekoBot.Bot;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class BuyBookTests
{
    private const string Line = "2026-12-23 [14:56:38] 🛍 Satın alındı: Fasulyeli Hamur (41 adet) — 2,05 milyon yang, satıcı Veli (tanesi 50.000; 102/500).";

    [Fact]
    public void Purchases_are_read_from_the_log()
    {
        var book = new BuyBook();
        Assert.True(book.Take("Ali", Line));
        Assert.False(book.Take("Ali", Line)); // the same line again
        Assert.True(book.Take("Ali", "2026-12-23 [15:00:00] 🛍 Satın alındı: Kan Taşı — 500.000 yang, satıcı Can (tanesi 500.000; 1/2)."));
        Assert.False(book.Take("Ali", "2026-12-23 [15:00:00] 🛍 Satılmış: Kan Taşı — 500.000 yang artık Can dükkanında yok."));
        Assert.Equal(new Purchase(new(2026, 12, 23, 14, 56, 38), "Ali", "Fasulyeli Hamur", 41, 2_050_000, "Veli"), book.All[0]);
        Assert.Equal((1, 500_000L, "Kan Taşı"), (book.All[1].Count, book.All[1].Price, book.All[1].Item));
    }

    [Fact]
    public void The_book_is_kept_and_begun_from_the_logs()
    {
        string folder = Directory.CreateTempSubdirectory("alis").FullName;
        try
        {
            string recent = Line.Replace("2026-12-23", DateTime.Today.ToString("yyyy-MM-dd"));
            File.WriteAllText(Path.Combine(folder, "Ali" + AllLogs.LogEnd), recent + "\r\n");
            BuyBook.Took(folder, "Can", ["başka satır"]);
            Assert.Single(BuyBook.Read(folder).All);
            BuyBook.Took(folder, "Can", [recent.Replace("14:56:38", "15:10:00") + "\r\n"]);
            Assert.Equal(["Ali", "Can"], BuyBook.Read(folder).All.Select(p => p.Bot));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Telegram_tells_them_with_the_average()
    {
        var now = new DateTime(2026, 12, 24, 10, 0, 0);
        string text = TelegramAnswers.BoughtOf([new(now.AddHours(-1), "Ali", "Hamur", 10, 500_000, "Veli"), new(now.AddDays(-1), "Ali", "Hamur", 10, 300_000, "Can")], now);
        Assert.Contains("20 adet", text);
        Assert.Contains("09:00 · 10 adet", text);
        Assert.Contains("Veli (Ali)", text);
        Assert.Contains("henüz", TelegramAnswers.BoughtOf([], now));
    }
}
