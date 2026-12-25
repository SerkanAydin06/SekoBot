using SekoBot.Bot;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class TelegramMetTests
{
    private static readonly DateTime Now = new(2026, 12, 25, 7, 0, 0);

    [Fact]
    public void Who_killed_us_comes_first_and_yesterdays_are_left_out()
    {
        var players = new Dictionary<string, PlayerRecord>
        {
            ["Ali"] = new() { Level = 34, Last = Now, Events = [new(Now.AddMinutes(-5), "Bir", PlayerDid.Near)] },
            ["Can"] = new() { Last = Now, Events = [new(Now.AddHours(-3), "Bir", PlayerDid.Kill), new(Now.AddHours(-2), "Iki", PlayerDid.Kill)] },
            ["Veli"] = new() { Last = Now, Events = [new(Now.AddDays(-2), "Bir", PlayerDid.Kill)] },
        };
        string text = TelegramAnswers.Met(players, n => n == "Can", Now);
        Assert.Contains("2 oyuncu", text);
        Assert.Contains("• Can ⛔: 2 kez öldürdü\n   son: 05:00 · Bir, Iki", text);
        Assert.Contains("• Ali (Sv 34): 1 kez yanımızda durdu", text);
        Assert.True(text.IndexOf("Can", StringComparison.Ordinal) < text.IndexOf("Ali", StringComparison.Ordinal));
        Assert.Contains("son: dün 05:00", TelegramAnswers.Met(players, _ => false, Now.AddDays(1).AddHours(-3)));
        Assert.DoesNotContain("Veli", text);
        Assert.Contains("yok", TelegramAnswers.Met([], _ => false, Now));
    }

    [Fact]
    public void Pings_tell_the_last_hour_and_the_day()
    {
        var utc = new DateTime(2026, 12, 25, 4, 0, 0, DateTimeKind.Utc);
        var book = new LinkBook { Vpn = "Vpn", Steps = [new() { At = utc.AddHours(-5), N = 10, Sum = 3000, Min = 300, Max = 400, Drops = 1 }, new() { At = utc.AddMinutes(-20), N = 10, Sum = 1000, Min = 90, Max = 110, Sway = 50 }] };
        string text = TelegramAnswers.Pings([new("Ali", book)], utc);
        Assert.Contains("🟢 Ali (Vpn): 100 ms", text);
        Assert.Contains("ortalama 200, en çok 400 ms", text);
        Assert.Contains("oyundan 1 kez düştü", text);
        Assert.Contains("ölçülmedi", TelegramAnswers.Pings([], utc));
    }

    [Fact]
    public void Every_answer_command_is_in_the_menu_and_the_help()
    {
        foreach (string command in TelegramAnswers.Commands)
        {
            Assert.Contains(TelegramText.Menu, m => m.Command == command);
            Assert.Contains("/" + command + " ", TelegramText.Help);
        }
        Assert.Equal("oyuncular", TelegramAnswers.Meant("oyuncu"));
    }
}
