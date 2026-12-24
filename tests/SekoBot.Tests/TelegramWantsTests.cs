using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class TelegramWantsTests
{
    [Theory]
    [InlineData("dolunay +8 5m", "dolunay +8", 5_000_000)]
    [InlineData("dolunay +8", "dolunay +8", 0)]
    [InlineData("kutsama 5 milyon", "kutsama", 5_000_000)]
    [InlineData("kutsama <800k", "kutsama", 800_000)]
    [InlineData("kutsama 800k altı", "kutsama", 800_000)]
    [InlineData("kavrama taşı 3", "kavrama taşı 3", 0)]
    [InlineData("altın yüzük 70000", "altın yüzük", 70_000)]
    public void ThePriceIsTakenFromTheWords(string words, string item, long most) => Assert.Equal((item, most), TelegramWants.Read(words));

    [Fact]
    public void TheListIsChanged()
    {
        var list = new List<MarketWant> { new() { Name = "Altın Yüzük", MaxPrice = 70_000, BuyMost = 10 } };
        var want = TelegramWants.Want("dolunay", 5_000_000, "Dolunay Kılıcı+8", -1);
        Assert.Equal("Dolunay Kılıcı", want.Name);
        Assert.Equal("Dolunay Kılıcı+8", TelegramWants.Want("dolunay +8", 0, "Dolunay Kılıcı+8", 8).Name);
        var bonus = TelegramWants.Want("küpe max hp", 0, "Tahta Küpe+3" + SekoBot.Bot.MarketPrice.BonusMark + "Max. HP +1000, EXP bonusu +5", -1);
        Assert.Equal(("küpe", "Max. HP", 0), (bonus.Name, Assert.Single(bonus.Bonuses).Name, bonus.Bonuses[0].Min));
        Assert.Empty(TelegramWants.Want("dolunay", 0, "Dolunay Kılıcı+8" + SekoBot.Bot.MarketPrice.BonusMark + "Beceri hasarı +3", -1).Bonuses);
        Assert.True(TelegramWants.Add(list, want).Changed);
        Assert.False(TelegramWants.Add(list, new() { Name = "dolunay kılıcı", MaxPrice = 5_000_000 }).Changed);
        Assert.True(TelegramWants.Add(list, new() { Name = "dolunay kılıcı", MaxPrice = 6_000_000 }).Changed);
        Assert.Equal((2, 6_000_000, 0), (list.Count, list[1].MaxPrice, list[1].BuyMost));
        // What is bought by itself keeps its price, whatever is written.
        Assert.False(TelegramWants.Add(list, new() { Name = "Altın Yüzük", MaxPrice = 900_000 }).Changed);
        Assert.Equal(70_000, list[0].MaxPrice);
        Assert.Same(list[1], TelegramWants.Meant(list, "dolunay kilici"));
        Assert.Null(TelegramWants.Meant(list, "ı"));
        Assert.Contains("şu an satan görülmedi", TelegramWants.List(list, _ => null));
        var buttons = TelegramWants.Buttons([new() { Name = new string('ş', 60) }]);
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(buttons[0][0].Command) <= 64);
        Assert.Equal("arananlar", TelegramHub.Question("sor birak Altın Yüzük")!.Value.Buttons[0][1].Command);
    }
}
