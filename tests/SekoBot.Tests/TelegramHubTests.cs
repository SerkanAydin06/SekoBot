using System.Text.Json;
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
}
