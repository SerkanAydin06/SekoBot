using SekoBot.Bot;
using SekoBot.Memory;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class InsightTests
{
    private static readonly DateTime Day = new(2026, 12, 24);
    private static GrowthMark Mark(double at, double run, int kills, long exp = 0, int deaths = 0) => new(Day.AddMinutes(at), run, kills, exp, 0, deaths);
    private static Growth.Sum All(Growth g) => Growth.SumOf(g.Hours);

    [Fact]
    public void The_colours_go_to_those_who_play()
    {
        static Growth Played(DateTime at, double minutes) => new() { Hours = [new GrowthHour { At = at, Farm = minutes }] };
        var all = new Dictionary<string, Growth> { ["Son"] = Played(Day, 30), ["Bir"] = Played(Day.AddDays(-2), 10) };
        for (int i = 0; i < 10; i++)
            all["Eski" + i] = Played(Day.AddDays(-40), 5000);
        // Much more was played by the others, but long ago.
        var order = GrowthChart.Order(all);
        Assert.Contains("Son", order.Take(GrowthChart.Colors.Length));
        Assert.Contains("Bir", order.Take(GrowthChart.Colors.Length));
        Assert.Equal(all.Count, order.Count);

        // More on the last day than there are colours: those who played least go together.
        for (int i = 0; i < 10; i++)
            all["Yeni" + i] = Played(Day, 100 + i);
        Assert.Equal(Enumerable.Range(2, 8).Select(i => "Yeni" + i), GrowthChart.Order(all).Take(GrowthChart.Colors.Length));
    }

    [Fact]
    public void TheFirstLookIsSpreadOverTheRunSoFar()
    {
        var g = new Growth();
        g.Note(Mark(150, 90, 900, 9000), true, 20); // 01:00 – 02:30
        Assert.Equal([(1, 600, 6000L, 60.0), (2, 300, 3000L, 30.0)], g.Hours.Select(h => (h.At.Hour, h.Kills, h.Exp, Math.Round(h.Farm, 6))));
    }

    [Fact]
    public void OnlyWhatWasAddedCounts()
    {
        var g = new Growth();
        g.Note(Mark(10, 10, 100, 1000), true, 20);
        g.Note(Mark(11, 11, 110, 1100), true, 20);
        g.Note(Mark(11.1, 11, 110, 1100), true, 20);
        Assert.Equal((110, 1100L, 11.0), (All(g).Kills, All(g).Exp, Math.Round(All(g).Farm, 6)));
        // Dying takes EXP away: nothing negative.
        g.Note(Mark(12, 12, 111, 900, 1), true, 20);
        Assert.Equal((1100L, 1), (All(g).Exp, All(g).Deaths));
    }

    [Fact]
    public void ANewRunStartsFromNothing()
    {
        var g = new Growth();
        g.Note(Mark(60, 60, 600, 6000), true, 20);
        g.Note(Mark(70, 2, 20, 200), true, 20);
        g.Note(Mark(75, 7, 70, 700), true, 20);
        Assert.Equal((670, 6700L), (All(g).Kills, All(g).Exp));
    }

    [Fact]
    public void ARunGoingOnAfterAnUpdateIsNotCountedTwice()
    {
        var g = new Growth();
        g.Note(Mark(60, 60, 600, 6000), true, 20);
        g.Note(Mark(60.5, 0, 0), true, 20); // restarted: nothing yet
        g.Note(Mark(61, 61, 605, 6050), true, 20); // the run's numbers are back
        Assert.Equal((605, 6050L), (All(g).Kills, All(g).Exp));
        Assert.InRange(All(g).Farm, 60, 62);
    }

    [Fact]
    public void RunsAreTakenFromTheLogOnce()
    {
        var g = new Growth();
        g.TakeLog(
        [
            "2026-12-24 [00:34:00] Oturum: 34 dk · 500 mob (927/sa) · 672.783 EXP (1.196.935/sa) · 10.291 yang · 41 iksir · 0 ölüm",
            "2026-12-24 [00:35:00] başka satır",
            // The same run after a 20 minute break and two updates: its start seems to have moved.
            "2026-12-24 [03:20:00] Oturum: 180 dk · 1.500 mob (916/sa) · 2.000.000 EXP (1/sa) · +1 seviye (Sv 28) · 30.000 yang · 5 iksir · 2 ölüm",
            // Started anew at 04:00.
            "2026-12-24 [04:10:00] Oturum: 10 dk · 100 mob (1/sa) · 1.000 EXP (1/sa) · 50 yang · 5 iksir · 0 ölüm",
            // After "until": left to the live counters.
            "2026-12-24 [06:00:00] Oturum: 60 dk · 100 mob (1/sa) · 1.000 EXP (1/sa) · 50 yang · 5 iksir · 0 ölüm",
        ], Day.AddHours(5));
        Assert.Equal((1600, 2_001_000L, 30_050L, 2, 28), (All(g).Kills, All(g).Exp, All(g).Yang, All(g).Deaths, All(g).Level));
        Assert.Equal(190, All(g).Farm, 3);
    }

    [Theory]
    [InlineData("43 dk", 43), InlineData("9 sa 10 dk", 550), InlineData("", 0), InlineData("1 gün 2 sa", 1560)]
    public void RunTimeIsRead(string text, double minutes) => Assert.Equal(minutes, Growth.Minutes(text));

    [Fact]
    public void TheHistoryIsKeptInAFile()
    {
        string folder = Directory.CreateTempSubdirectory("gelisim").FullName;
        try
        {
            Growth.Took(folder, "Ali", 30, 300, 3000, 5, 0, true, 20, Day.AddHours(3));
            var all = Growth.All(folder);
            Assert.Equal(300, Growth.SumOf(all["Ali"].Hours).Kills);
            Growth.Took(folder, "Ali", 32, 320, 3200, 5, 0, true, 20, Day.AddHours(3).AddMinutes(2));
            Assert.Equal(320, Growth.SumOf(Growth.All(folder)["Ali"].Hours).Kills);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void AMobIsWorthItsYangAndDrops()
    {
        var maps = new Dictionary<string, Dictionary<int, MobDrops>>
        {
            ["c1"] = new()
            {
                [1] = new MobDrops { Kills = 400, Yang = 4000, Items = new() { [900001] = 40 } },
                [2] = new MobDrops { Kills = 5, Yang = 5_000_000 },
            },
        };
        var mobs = MobWorth.Of(maps, new Dictionary<int, MobKind> { [1] = new() { Name = "Kurt", Level = 9, Exp = 70 } }, _ => (500, true));
        Assert.Equal(["Kurt", "Mob 2"], mobs.Select(m => m.Name)); // too few kills: last
        Assert.Equal(10 + 0.1 * 500, mobs[0].Worth, 6);
        Assert.False(mobs[1].Sure);
    }

    [Fact]
    public void ThePriceToPutUp()
    {
        ItemStats Stat(string name, double min, int listings) => new(name, 5, listings, listings, min, "", 1, min, min, min, 5);
        MarketSales.SoldItem Sold(string key, double price, int sales) => new(key, price, sales, sales, Day);
        var rows = SaleGuide.Of([Sold("Hızlı", 1000, 70), Sold("Uçuk", 1000, 7), Sold("Yok", 500, 7), Sold("Az", 1, 1)],
            new Dictionary<string, ItemStats> { ["Hızlı"] = Stat("Hızlı", 900, 10), ["Uçuk"] = Stat("Uçuk", 9_000_000, 90) }, 30).ToDictionary(r => r.Key);
        Assert.Equal(3, rows.Count);
        Assert.Equal((899.0, SaleGuide.Pace.Fast), (rows["Hızlı"].Suggest, rows["Hızlı"].Pace)); // under the cheapest
        Assert.Equal((1000.0, SaleGuide.Pace.Slow), (rows["Uçuk"].Suggest, rows["Uçuk"].Pace)); // a silly price: what it sold at
        Assert.Equal(500, rows["Yok"].Suggest);
    }

    [Fact]
    public void NumbersAreSaidShort()
    {
        Assert.Equal(["1 Mn", "999", "12,3 Mn"], new[] { 999_999.0, 999, 12_300_000 }.Select(InsightForm.Short));
        Assert.Equal(["%12", "%0,8", "1 / 1.000"], new[] { 0.12, 0.008, 0.001 }.Select(InsightForm.Odds));
        Assert.Equal([1, 2.5, 50], new[] { 0.9, 2.1, 41 }.Select(GrowthChart.Round));
    }
}
