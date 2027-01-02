using SekoBot.Bot;
using SekoBot.Memory;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class PeopleTests
{
    private const string Day = "2026-12-24 ";

    private static PlayerBook Book(params string[] lines)
    {
        var book = new PlayerBook();
        foreach (string line in lines)
            book.Take("Botum", Day + line, n => n == "Kardeş");
        return book;
    }

    [Fact]
    public void WhoDidWhatIsReadOutOfTheLog()
    {
        var book = Book(
            "[12:35:59] ⚔ Bir oyuncu saldırıyor (Kurt Adam, Tilki); karşılık veriliyor (kaçarsa kovalanmaz).",
            "[12:36:00] ⚔ Karakter oyuncu tarafından öldürüldü (öldüren: Tilki (bizi hedef almıştı)); hemen dirilmiyor, gidip gitmedikleri izleniyor.",
            "[12:36:00] ⚔ 15 dakikada ikinci kez oyuncu tarafından öldürüldü (öldüren: Tilki (bizi hedef almıştı)); şehirde dirilinecek, kanal değiştirilecek, sonra satıcıya gidilecek.",
            "[12:36:45] 🎬 Tilki 10 sn'dir yanımızda; video kaydı başladı (Sv 61, Ninja, Ay Işığı).",
            "[12:37:45] 🎬 Eski 10 sn'dir yanımızda; video kaydı başladı.");
        var fox = book.Players["tilki"];
        Assert.Equal((1, 1, 1), (fox.Of(PlayerDid.Attack), fox.Of(PlayerDid.Kill), fox.Of(PlayerDid.Near)));
        Assert.Equal((61, "Ninja, Ay Işığı"), (fox.Level, fox.About));
        Assert.Equal(1, book.Players["Kurt Adam"].Of(PlayerDid.Attack));
        Assert.Equal(1, book.Players["Eski"].Of(PlayerDid.Near));
        Assert.True(fox.Danger > book.Players["Kurt Adam"].Danger);
    }

    [Fact]
    public void MessagesBothWaysAreKept()
    {
        var book = Book("[12:19:21] 💬 Fısıltı — Alici (Sv 21): kaça: 100 e", "[12:20:21] ✉ Mesaj gönderildi: Alici ← \"80 olur\"",
            "[12:21:21] 🤝 Takas isteği: Alici (Sv 21)", "[12:22:21] 💬 Fısıltı — SYSTEM: Seviye Atladın!", "[12:23:21] 💬 Fısıltı — Kardeş (Sv 5): sa");
        var buyer = Assert.Single(book.Players).Value;
        Assert.Equal(["kaça: 100 e", "80 olur", "Takas isteği"], buyer.Events.Select(e => e.Text));
        Assert.Equal(21, buyer.Level);
    }

    [Fact]
    public void TheSameLineTwiceCountsOnce()
    {
        const string line = "[12:37:45] 🎬 Eski 10 sn'dir yanımızda; video kaydı başladı.";
        Assert.Equal(1, Book(line, line).Players["Eski"].Of(PlayerDid.Near));
        Assert.Empty(Book("[12:00:00] 🛒 Eski (Sv 5): 3 ürün", "bozuk satır 🎬").Players);
    }

    [Fact]
    public void OldAcquaintancesAreForgotten()
    {
        var book = Book("[12:37:45] 🎬 Duran 10 sn'dir yanımızda; video kaydı başladı.", "[12:19:21] 💬 Fısıltı — Yazan: sa");
        book.Tidy(new DateTime(2027, 2, 1));
        Assert.Equal(["Yazan"], book.Players.Keys);
        book.Tidy(new DateTime(2027, 5, 1));
        Assert.Empty(book.Players);
    }

    [Fact]
    public void TheBookIsMadeFromTheLogsAndGoesOn()
    {
        string folder = Directory.CreateTempSubdirectory("oyuncu").FullName;
        try
        {
            File.WriteAllLines(Path.Combine(folder, "Botum.gunluk.txt"), [Day + "[12:19:21] 💬 Fısıltı — Biri: sa"]);
            AllLogs.Save(folder, new BotNews("Botum", [Day + "[12:20:21] 💬 Fısıltı — Biri: as" + Environment.NewLine], null));
            Assert.Equal(2, PlayerBook.Read(folder).Players["Biri"].Of(PlayerDid.Whisper));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void TheBagGoesIntoItsOwnFile()
    {
        string folder = Directory.CreateTempSubdirectory("servet").FullName;
        try
        {
            var lots = Wealth.Lots([new(3, 11, 1), new(12, 27001, 100), new(13, 27001, 50), new(14, 0, 1)]);
            Assert.Equal([new BagLot(11, 1, "", true), new BagLot(27001, 150)], lots);
            var card = new BotCard("Ali", 30, "", Tone.Neutral, true, 1, 1, 5, 1, 1, 10, 100, 5, 0, "5 dk", Mode: "Farm", Money: 5000, Bag: lots);
            AllLogs.Save(folder, new BotNews("Ali", [], card));
            Assert.DoesNotContain("27001", File.ReadAllText(Path.Combine(folder, "Ali.durum.json")));
            var holder = Assert.Single(Wealth.Of(folder, new Dictionary<string, ItemStats>(), new Dictionary<string, MarketSales.SoldItem>(), _ => false, DateTime.Now));
            Assert.Equal((5000L, 2), (holder.Money, holder.Lines.Count));
            Assert.Equal(5000, Growth.All(folder)["Ali"].Hours[^1].Money);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void APieceIsPricedAtWhatItReallySellsFor()
    {
        var sold = new Dictionary<string, MarketSales.SoldItem> { ["Taş"] = new("Taş", 900, 5, 5, DateTime.Now), ["Az"] = new("Az", 900, 1, 1, DateTime.Now) };
        var none = new Dictionary<string, ItemStats>();
        Assert.Equal((900.0, Wealth.From.Sold), Wealth.Price("Taş", "", 10, none, sold));
        Assert.Equal((10.0, Wealth.From.Shop), Wealth.Price("Az", "", 10, none, sold));
        Assert.Equal((0.0, Wealth.From.None), Wealth.Price("Yok", "", 0, none, sold));
    }

    [Fact]
    public void TheReportIsAPicture()
    {
        var now = new DateTime(2026, 12, 24, 15, 0, 0);
        var growth = new Growth();
        growth.Note(new GrowthMark(now.AddDays(-1), 120, 900, 5_000_000, 90_000, 1), true, 27);
        var all = new SortedDictionary<string, Growth> { ["Ali"] = growth };
        Assert.Null(ReportPicture.Make(all, Growth.Span.Today, now, []));
        var picture = ReportPicture.Make(all, Growth.Span.Yesterday, now, [("Tilki", 2)]);
        Assert.Equal([0xFF, 0xD8], picture!.Take(2).Select(b => (int)b));
        Assert.Equal([Growth.Span.Yesterday, Growth.Span.Week, Growth.Span.Today], new[] { "dün", " HAFTA", "" }.Select(ReportPicture.SpanOf));
        Assert.Equal(Growth.Span.All, ReportPicture.SpanOf("Toplam"));
        // A day of fishing alone is in the report too.
        var fisher = new Growth();
        fisher.Note(new GrowthMark(now, 90, 0, 0, 0, 0), false, 12);
        Assert.NotNull(ReportPicture.Make(new() { ["Veli"] = fisher }, Growth.Span.Today, now, []));

        // What a span is compared with: nothing for the whole time.
        Assert.Equal((DateTime.MinValue, DateTime.MinValue), Growth.RangeBefore(Growth.Span.All, now));
        Assert.Equal((now.Date.AddDays(-1), now.AddDays(-1)), Growth.RangeBefore(Growth.Span.Today, now));
        Assert.Equal((now.Date.AddDays(-2), now.Date.AddDays(-1)), Growth.RangeBefore(Growth.Span.Yesterday, now));

        // Potions an hour: only out of the minutes they were counted in.
        var drinker = new Growth { Places = [new() { Day = now.Date, Farm = 90, Potions = 60, PotionMinutes = 30 }, new() { Day = now.Date.AddDays(-1), Potions = 9, PotionMinutes = 2 }] };
        Assert.Equal(120, drinker.PotionHour(now.Date, now.Date.AddDays(1))!.Value, 3);
        Assert.Null(drinker.PotionHour(now.Date.AddDays(-1), now.Date));

        // Market and fishing are told apart, also once the hours are put away.
        var both = new Growth();
        both.Note(new GrowthMark(now.AddHours(-3), 60, 0, 0, 0, 0), false, 12);
        both.Note(new GrowthMark(now.AddHours(-2), 120, 0, 0, 0, 0), false, 12, fishing: true);
        both.PutAway(now.AddDays(1));
        var spent = Growth.SumOf(both.Within(DateTime.MinValue, now.AddDays(1)));
        Assert.Equal((60.0, 60.0), (Math.Round(spent.Market), Math.Round(spent.Fishing)));
    }

    [Fact]
    public void WhatIsPutAwayStaysInTheTotal()
    {
        var day = new DateTime(2027, 1, 10, 12, 0, 0);
        var growth = new Growth();
        growth.Add(100, 1_000, 50, 1, 30, day, true, 20);
        growth.Add(0, 0, 0, 0, 20, day.AddDays(1), false, 20);
        growth.Add(7, 70, 5, 0, 10, day.AddDays(100), true, 25);
        growth.Places.Add(new PlaceDay { Day = day.Date, Potions = 9 });
        growth.Places.Add(new PlaceDay { Day = day.AddDays(100).Date, Potions = 2 });
        var (from, to, _) = Growth.Range(Growth.Span.All, day.AddDays(100));
        var before = Growth.SumOf(growth.Within(from, to));
        growth.PutAway(day.AddDays(50));
        growth.PutAway(day.AddDays(50)); // again: nothing twice
        Assert.Equal(before, Growth.SumOf(growth.Within(from, to)));
        Assert.Equal((30.0 + 10, 20.0, 107, 11), (Math.Round(before.Farm), Math.Round(before.Other), before.Kills, growth.PotionsIn(from, to)));
        Assert.Single(growth.Older);
        Assert.Equal(2, growth.PotionsIn(day.AddDays(94).Date, to));
    }

    [Theory]
    [InlineData(5, "GÜN GÜN", 6)]
    [InlineData(60, "HAFTA HAFTA", 9)]
    [InlineData(200, "AY AY", 7)]
    public void TheWholeTimeFitsInItsBars(int days, string by, int bars)
    {
        var now = new DateTime(2027, 7, 20, 15, 0, 0);
        var (edges, head, _) = ReportPicture.Bars(Growth.Span.All, now, now.AddDays(-days));
        Assert.Equal((by, bars), (head, edges.Length - 1));
        Assert.True(edges[0] <= now.AddDays(-days) && edges[^1] > now);
    }
}
