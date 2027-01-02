using System.Text.Json;
using SekoBot.Bot;
using SekoBot.UI;
using SekoBot.Update;
using Xunit;

namespace SekoBot.Tests;

public class TelegramHubTests
{
    private static readonly string[] Bots = ["Alıcan", "Alper", "MaviKurt"];

    private static TelegramHub.Bot Bot(string name, bool running = true, string mode = "Farm", int minutes = 0, string now = "Saldırıyor") =>
        new(name, new BotCard(name, 25, now, Tone.Green, running, 0.8, 1, 30, 900, 800, 1200, 500_000, 7000, 0, "1 sa 0 dk", Mode: mode), TimeSpan.FromMinutes(minutes));

    [Theory]
    [InlineData("/dur mavikurt", "dur", "MaviKurt")]
    [InlineData("ekran mavi", "ekran", "MaviKurt")]
    [InlineData("/start ALPER", "basla", "Alper")]
    [InlineData("/durum kurt", "durum", "MaviKurt")]
    [InlineData("Başla alican", "basla", "Alıcan")]
    public void ABotIsNamed(string text, string what, string who)
    {
        var said = TelegramHub.Parse(text, Bots);
        Assert.Equal(what, said?.What);
        Assert.Equal(who, Assert.Single(said!.Value.Names));
    }

    [Theory]
    [InlineData("/dur")]
    [InlineData("/dur al")] // two begin so
    [InlineData("/dur kimse")]
    [InlineData("/ara mavi")]
    [InlineData("yaz mavi selam")]
    public void NoBotIsNamed(string text) => Assert.Null(TelegramHub.Parse(text, Bots));

    [Fact]
    public void AllOfThem()
    {
        Assert.Equal(Bots, TelegramHub.Parse("/dur hepsi", Bots)?.Names);
        Assert.Equal(Bots, TelegramHub.Parse("/ekran HEPSİNİ", Bots)?.Names);
        Assert.Null(TelegramHub.Parse("/dur hepsi", []));
    }

    [Fact]
    public void TheListTellsEachBot()
    {
        string list = TelegramHub.List([Bot("Alper"), Bot("MaviKurt", minutes: 9), Bot("Alıcan", running: false, now: "Durdu")], new DateTime(2026, 1, 2, 3, 4, 0));
        Assert.StartsWith("🤖 Botlar · 1/3 çalışıyor · 03:04", list);
        Assert.Contains("🟢 Alper · Sv 25 · Farm", list);
        Assert.Contains("9 dakikadır haber yok", list);
        Assert.Contains("🔴 Alıcan", list);
        Assert.Contains("Tüm günlükler", TelegramHub.List([], DateTime.Now));
    }

    [Fact]
    public void EveryButtonFitsAndIsACommand()
    {
        string name = new('W', 24);
        var all = TelegramHub.ListButtons([Bot(name), Bot("Alper")]).Concat(TelegramHub.BotButtons(name, true)).Concat(TelegramHub.BotButtons(name, false)).SelectMany(r => r).ToList();
        Assert.All(all, b => Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(b.Command), 1, 64));
        foreach (var b in all.Where(b => b.Command.StartsWith("sor ")))
        {
            var (ask, buttons) = TelegramHub.Question(b.Command)!.Value;
            Assert.Contains("?", ask);
            Assert.NotNull(TelegramHub.Parse(buttons[0][0].Command, [name, "Alper"]));
        }
        Assert.Null(TelegramHub.Question("dur hepsi"));
        Assert.Null(TelegramHub.Question("sor sil hepsi"));
    }

    [Fact]
    public void ANoticeHasItsBotsButtons()
    {
        Assert.Equal("ekran Alper", TelegramHub.NoticeButtons("⚠ Alper 12 dakikadır duruyor.", Bots)?[0][0].Command);
        Assert.Null(TelegramHub.NoticeButtons("⚠ Bilinmeyen 12 dakikadır duruyor.", Bots));
    }

    [Fact]
    public void AMessageAndAPressAreRead()
    {
        using var json = JsonDocument.Parse("""
            {"ok":true,"result":[
              {"update_id":5,"message":{"message_id":1,"chat":{"id":77},"text":"/durum","reply_to_message":{"text":"önceki"}}},
              {"update_id":6,"callback_query":{"id":"abc","from":{"id":1},"data":"ekran Ali","message":{"message_id":42,"chat":{"id":77}}}},
              {"update_id":7,"edited_message":{"chat":{"id":77}}}]}
            """);
        var said = TelegramNotifier.Said(json.RootElement);
        Assert.Equal(new TelegramSaid(5, "77", "/durum", "önceki"), said[0]);
        Assert.Equal(new TelegramSaid(6, "77", "ekran Ali", "", "abc", 42), said[1]);
        Assert.Equal(new TelegramSaid(7, "", ""), said[2]);
    }

    [Fact]
    public void DeathsAndWealthAndFlipsInWords()
    {
        var now = new DateTime(2026, 1, 2, 12, 0, 0);
        Assert.Contains("hiç ölüm yok", TelegramAnswers.Deaths([("Ali", new DeathNote(now.AddDays(-3), "c1", 20, "", "", []))], now));
        string deaths = TelegramAnswers.Deaths([("Ali", new DeathNote(now.AddHours(-3), "c1", 20, "Veli", "", [])), ("Can", new DeathNote(now.AddHours(-1), "c1", 20, "", "", [])), ("Ali", new DeathNote(now.AddHours(-5), "c1", 20, "", "", []))], now);
        Assert.StartsWith("💀 Son 24 saatte 3 ölüm: Ali 2, Can 1", deaths);
        Assert.Contains("09:00 Ali", deaths);
        string wealth = TelegramAnswers.WealthOf([new Wealth.Holder("Ali", now, 1_000_000, [new("Kılıç", "", 5, 2, false, 500_000, Wealth.From.Sold)], null)], now);
        Assert.Contains("Ali: ≈ 2 milyon", wealth);
        Assert.Contains("2 × Kılıç", wealth);
        var listing = new MarketListing("Taş", 10, 1_000_000, 100_000, "", 1, "Satan", 0, 0, now.AddMinutes(-5));
        string flips = TelegramAnswers.Flips([new Flips.Row("Taş", 5, 300_000, 20, 12, [listing], 0)], now);
        Assert.Contains("Taş — 10 adet", flips);
        Assert.Contains("Satan", flips);
        Assert.Contains("yok", TelegramAnswers.Flips([], now));
        Assert.Contains("Hedef yok", TelegramAnswers.GoalsOf([], now));
    }

    [Fact]
    public void TheRecordsGiveAdvice()
    {
        var now = new DateTime(2026, 1, 2, 12, 0, 0);
        static PlaceDay Day(string map, int x, double hours, long exp, int level, int deaths = 0) => new() { Day = new(2026, 1, 2), Map = map, X = x, Y = 100, Farm = hours * 60, Exp = exp, Level = level, Deaths = deaths };
        var places = FarmPlaces.Of([("Ali", [Day("c1", 100, 3, 1_500_000, 28)]), ("Can", [Day("c1", 900, 2, 2_000_000, 29)]), ("Pro", [Day("c1", 500, 5, 50_000_000, 60)])], now.Date);
        var card = Bot("Ali").Card with { Place = new PlaceNote("c1", 105, 100), Points = "2 beceri puanı" };
        var tips = Advice.Of([("Ali", card)], places, [], [], new Dictionary<string, double> { ["Ali"] = 240, ["Can"] = 110, ["Veli"] = 120 }, now);
        Assert.Contains(tips, t => t.Title.Contains("(900, 100)") && t.Why.Contains("1 milyon"));
        Assert.DoesNotContain(tips, t => t.Title.Contains("(500, 100)")); // far stronger ones
        Assert.Contains(tips, t => t.Title.Contains("dağıtılmamış puan"));
        Assert.Contains(tips, t => t.Title.Contains("Ali bağlantısı yavaş: 240 ms"));
        Assert.Equal(3, tips.Count);
        var killer = Enumerable.Range(1, 3).Select(h => ("Can", new DeathNote(now.AddHours(-h), "c1", 20, "Veli", "", [])));
        Assert.Contains("Veli son 24 saatte 3 kez", Assert.Single(Advice.Of([], [], killer, [], new Dictionary<string, double>(), now)).Title);
        // At the best place already: nothing to tell.
        Assert.Empty(Advice.Of([("Can", Bot("Can").Card with { Place = new PlaceNote("c1", 900, 100) })], places, [], [], new Dictionary<string, double>(), now));
        Assert.Contains("yolunda", TelegramAnswers.Tips([]));
    }

    [Theory]
    [InlineData("⏹ Bot durdu: çanta dolu", "basla Ali")]
    [InlineData("🎣 Yem bitti gibi; balık tutma durdu.", "basla Ali")]
    [InlineData("🔴 Oyun kapatıldı (Ali).", "restart Ali")]
    [InlineData("💀 Karakter öldü.", "ekran Ali")]
    [InlineData("⚠ HP iksiri bitti!", "ekran Ali")]
    public void ANoticeHasWhatCanBeDoneUnderIt(string text, string first)
    {
        Assert.Equal(first, TelegramHub.Under(text, "Ali", true)![0][0].Command);
        Assert.Null(TelegramHub.Under(text, "Ali", false)); // nobody would read the press
        Assert.Null(TelegramHub.Under(text, "", true));
    }

    [Fact]
    public void GoodNewsHaveNoButtons() => Assert.Null(TelegramHub.Under("🎉 Seviye atladın: Sv 21!", "Ali", true));

    [Theory]
    [InlineData("/dur Zeynep", "Zeynep")]
    [InlineData("basla Zeynep", "Zeynep")]
    [InlineData("/basla pazar", null)]
    [InlineData("/dur", null)]
    [InlineData("yaz Ali selam", null)]
    public void ABotNotKnownIsNotTakenForThisOne(string text, string? name) => Assert.Equal(name, TelegramHub.Unknown(text));

    [Fact]
    public void ADeathIsToldWithItsReason()
    {
        var note = new SekoBot.Bot.DeathNote(new DateTime(2027, 1, 2), "Vadi", 20, "", "", [[20, 90, 9, 0, 40, 0], [10, 50, 9, 0, 39, 0], [0, 0, 9, 0, 39, 0]]);
        string text = SekoBot.Bot.DeathStory.Notice(note, 2, true);
        Assert.Contains("Vadi · Sv 20", text);
        Assert.Contains("Sebep: 9 mob", text);
        Assert.Contains("2. ölüm; dirilip", text);
        Assert.StartsWith("💀 Karakter öldü.", SekoBot.Bot.DeathStory.Notice(null, 0, false));
    }
}
