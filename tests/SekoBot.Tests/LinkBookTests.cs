using System.IO;
using SekoBot.Bot;
using SekoBot.Native;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class LinkBookTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 20, 32, 0, DateTimeKind.Utc);

    [Fact]
    public void Delays_are_put_together_by_five_minutes()
    {
        var meter = new LinkMeter();
        Assert.Null(meter.Recent());
        foreach (var (s, ms) in new (int, int?)[] { (0, 40), (5, 50), (10, null), (15, 44), (200, 60) })
            meter.Add(Now.AddSeconds(s), ms);
        var steps = meter.Recent()!;
        Assert.Equal(2, steps.Length);
        Assert.Equal((3, 1, 134.0, 16.0, 40, 50), (steps[0].N, steps[0].Lost, steps[0].Sum, steps[0].Sway, steps[0].Min, steps[0].Max));
        for (int i = 0; i < 20; i++)
            meter.Add(Now.AddMinutes(10 + i * 5), 30);
        Assert.Equal(LinkMeter.Sent, meter.Recent()!.Length);
    }

    [Fact]
    public void The_same_stretch_told_again_counts_once_and_the_fuller_stays()
    {
        var book = new LinkBook();
        var at = LinkMeter.StepOf(Now);
        Assert.True(book.Take(new LinkStep { At = at, N = 10, Sum = 400, Min = 30, Max = 50 }, Now));
        Assert.False(book.Take(new LinkStep { At = at, N = 10, Sum = 400, Min = 30, Max = 50 }, Now));
        Assert.True(book.Take(new LinkStep { At = at, N = 30, Lost = 1, Sum = 1500, Min = 20, Max = 90 }, Now));
        Assert.False(book.Take(new LinkStep { At = at.AddHours(5), N = 9 }, Now)); // a clock far ahead
        Assert.Equal(50, Assert.Single(book.Steps).Mean);
    }

    [Fact]
    public void Old_stretches_become_hours_and_nothing_is_lost()
    {
        var book = new LinkBook();
        for (int i = 0; i < 12 * 72; i++)
            book.Steps.Add(new LinkStep { At = LinkMeter.StepOf(Now).AddMinutes(-5 * (12 * 72 - 1 - i)), N = 60, Sum = 60 * 50, Min = 40, Max = 70 });
        book.Steps.Insert(0, new LinkStep { At = Now.AddDays(-LinkBook.KeepDays - 1), N = 5, Sum = 5 });
        book.Tidy(Now);
        int steps = book.Steps.Count;
        Assert.InRange(steps, 590, 620);
        Assert.Equal(12 * 72 * 60, book.Steps.Sum(s => s.N));
        book.Tidy(Now);
        Assert.Equal(steps, book.Steps.Count);
        Assert.All(book.Line(Now, 60, 72), s => Assert.Equal(50, s!.Mean));
        Assert.Null(book.Line(Now, 60, 100)[0]);
    }

    [Fact]
    public void Being_thrown_out_and_a_new_address_are_read_out_of_the_log()
    {
        var book = new LinkBook();
        Assert.True(book.FromLines(["2026-12-24 [21:00:00] 🌐 IP değişti: 1.2.3.4 → 5.6.7.8.", "2026-12-24 [21:01:00] Bot bekliyor: oyundan atıldı, giriş ekranında (bakım ya da bağlantı koptu).",
            "2026-12-24 [21:01:01] 🔌 Oyundan düşüldü (giriş ekranı); bot durduruldu.", "2026-12-24 [21:30:00] Bot bekliyor: oyundan çıkış molası."]));
        var step = Assert.Single(book.Steps);
        Assert.Equal((1, 1), (step.Drops, step.Moves));
    }

    [Fact]
    public void A_bots_news_keeps_its_ping_on_the_card_and_its_stretches_in_the_book()
    {
        string folder = Directory.CreateTempSubdirectory("baglanti").FullName;
        var card = new BotCard("Deneme", 20, "", Tone.Neutral, true, 1, 1, 1, 1, 1, 1, 1, 1, 0, "") { Ping = 48, Vpn = "Proton", Link = [new LinkStep { At = LinkMeter.StepOf(DateTime.UtcNow), N = 4, Sum = 192, Min = 47, Max = 49 }] };
        AllLogs.Save(folder, new BotNews("Deneme", [], card));
        AllLogs.Save(folder, new BotNews("Deneme", [], card));
        var book = LinkBook.All(folder)["Deneme"];
        Assert.Equal(("Proton", 4), (book.Vpn, book.Steps.Sum(s => s.N)));
        string kept = File.ReadAllText(Path.Combine(folder, "Deneme" + AllLogs.StatusEnd));
        Assert.Contains("\"Ping\":48", kept);
        Assert.Contains("\"Link\":null", kept);
    }

    [Theory]
    [InlineData("Ethernet0 Intel(R) 82574L", "")]
    [InlineData("ProtonVPN WireGuard Tunnel", "Proton")]
    [InlineData("Yerel Ağ Windscribe Windtun420", "Windscribe")]
    [InlineData("Ethernet 3 TAP-Windows Adapter V9", "VPN (Ethernet 3 TAP-Windows Adapter V9)")]
    [InlineData("Ethernet 4 HotspotShield WinTun Wintun Tunnel", "Hotspot Shield")]
    public void The_vpn_is_known_by_its_network_card(string card, string vpn) => Assert.Equal(vpn, ConnectionWatch.VpnOf(["Ethernet Realtek", card]));
}
