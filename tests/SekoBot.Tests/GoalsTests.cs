using System.IO;
using System.Text.Json;
using SekoBot.Bot;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class GoalsTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 20, 30, 0);
    private static string Folder() => Directory.CreateTempSubdirectory("hedef").FullName;

    private static List<GrowthHour> Hours(int count, long exp, long yang = 0, long? money = null, long step = 0) =>
        [.. Enumerable.Range(0, count).Select(i => new GrowthHour { At = Growth.HourOf(Now).AddHours(i - count), Farm = 60, Exp = exp, Yang = yang, Money = money + step * i })];

    [Fact]
    public void A_level_counts_the_rest_of_this_one_and_the_whole_ones_between()
    {
        var levels = new Dictionary<int, long> { [28] = 500, [29] = 600 };
        var (missing, guessed) = Goals.Missing(new Goal { Target = 30 }, new GoalNow(28, null, 100, 400), levels);
        Assert.Equal(1000, missing);
        Assert.False(guessed);
    }

    [Fact]
    public void A_level_nobody_was_in_is_guessed_longer_than_the_one_before()
    {
        var (missing, guessed) = Goals.Missing(new Goal { Target = 30 }, new GoalNow(28, null, 0, 1000), new Dictionary<int, long> { [27] = 800 });
        Assert.True(guessed);
        Assert.Equal(1000 + 1250, missing!.Value, 1);
    }

    [Fact]
    public void Without_the_experience_told_nothing_is_said()
    {
        Assert.Null(Goals.Missing(new Goal { Target = 30 }, new GoalNow(28, 5, null, null), new Dictionary<int, long>()).Missing);
        Assert.Null(Goals.Missing(new Goal { Target = 30 }, null, new Dictionary<int, long>()).Missing);
        Assert.Equal(0, Goals.Missing(new Goal { Target = 28 }, new GoalNow(28, 5, null, null), new Dictionary<int, long>()).Missing);
    }

    [Fact]
    public void The_speed_is_of_the_last_hours_farmed()
    {
        Assert.Equal(200, Goals.PerHour(false, [.. Hours(40, 100).Take(20), .. Hours(20, 200)], Now));
        Assert.Null(Goals.PerHour(false, [new GrowthHour { At = Now.AddHours(-1), Farm = 10, Exp = 50 }], Now));
    }

    [Fact]
    public void Yang_is_what_the_character_really_had_more_of()
    {
        Assert.Equal(400, Goals.PerHour(true, Hours(10, 0, yang: 1000, money: 5000, step: 400), Now)!.Value, 1);
        Assert.Equal(1000, Goals.PerHour(true, Hours(10, 0, yang: 1000), Now));
    }

    [Fact]
    public void A_goal_reached_is_told_once()
    {
        string folder = Folder();
        void Card(int level) => AllLogs.Save(folder, new BotNews("Ali", [], new BotCard("Ali", level, "", default, true, 1, 1, 1, 1, 1, 0, 0, 0, 0, "", LevelExp: 20, LevelLeft: 80)));
        Card(29);
        Goals.Add(folder, new Goal { Name = "Ali", Target = 30, SetAt = Now.AddHours(-5) });
        Assert.Empty(Goals.Tick(folder, Now));
        Assert.Equal(80, Goals.Load(folder)[0].Start);
        Card(30);
        Assert.Contains("Ali 30. seviye", Assert.Single(Goals.Tick(folder, Now)));
        Assert.Empty(Goals.Tick(folder, Now));
        Assert.Equal(100, Goals.Levels(folder).GetValueOrDefault(29) + Goals.Levels(folder).GetValueOrDefault(30) + 100);
    }

    [Fact]
    public void A_character_waiting_for_its_turn_keeps_how_far_it_was()
    {
        string folder = Folder();
        Goals.State Only() => Assert.Single(Goals.Of(Goals.Load(folder), Goals.Now(folder), new Dictionary<string, Growth>(), Goals.Levels(folder), Now));
        void Card(long exp) => AllLogs.Save(folder, new BotNews("Ali", [], new BotCard("Ali", 29, "", default, true, 1, 1, 1, 1, 1, 0, 0, 0, 0, "", LevelExp: exp, LevelLeft: 100 - exp)));
        Goals.Add(folder, new Goal { Name = "Ali", Target = 30, SetAt = Now });
        Card(20);
        Goals.Tick(folder, Now);
        Card(60);
        Goals.Tick(folder, Now.AddMinutes(1));
        Assert.False(Only().Away);
        // Out of the game: its status is taken away.
        File.Delete(Path.Combine(folder, "Ali" + AllLogs.StatusEnd));
        Assert.Empty(Goals.Tick(folder, Now.AddMinutes(2)));
        var s = Only();
        Assert.True(s.Away);
        Assert.Equal((29, 40d, 0.5), (s.Now!.Level, s.Missing!.Value, s.Done!.Value));
    }

    [Fact]
    public void A_levels_length_is_kept_once_told_twice()
    {
        string folder = Folder();
        Goals.Learn(folder, 28, 10, 90);
        Assert.Empty(Goals.Levels(folder));
        Goals.Learn(folder, 28, 30, 70);
        Assert.Equal(100, Goals.Levels(folder)[28]);
    }

    [Fact]
    public void The_event_book_counts_seen_lost_and_others()
    {
        var book = new EventBook();
        Assert.True(book.Take("Ali", "2026-12-24 [10:00:00] 🎁 Yere düştü: Fasulyeli Hamur (3 m) — alınıyor.\r\n"));
        book.Take("Ali", "2026-12-24 [10:01:00] 🎁 Yere düştü: Fasulyeli Hamur (12 m) — alınıyor.");
        book.Take("Ali", "2026-12-24 [10:01:30] 🎁 Yere düştü: Fasulyeli Hamur (2 m) — alınıyor.");
        book.Take("Ali", "2026-12-24 [10:02:00] ⭐ Alınamadı: Fasulyeli Hamur — artık yerde yok (bizimdi; son görüldüğünde 9 m).");
        book.Take("Ali", "2026-12-24 [10:03:00] ⭐ Alınamadı: Fasulyeli Hamur — artık yerde yok (başkasınındı).");
        Assert.False(book.Take("Ali", "2026-12-24 [10:04:00] ⭐ Fasulyeli Hamur: yerine geri dönülüyor (9 m)."));
        var c = book.Within("ali", Now.Date, Now)["Fasulyeli Hamur"];
        Assert.Equal((3, 1, 1, 1), (c.Seen, c.Missed, c.Others, c.Got));
        Assert.Empty(book.Within("Ali", Now.Date.AddDays(-2), Now.Date));
    }

    [Fact]
    public void The_logs_kept_are_taken_in_once()
    {
        string folder = Folder(), old = "2026-12-24 [10:00:00] 🎁 Yere düştü: Çorap (3 m) — alınıyor.\n", fresh = "2026-12-24 [11:00:00] 🎁 Yere düştü: Çorap (3 m) — alınıyor.\n";
        File.WriteAllText(Path.Combine(folder, "Ali" + AllLogs.LogEnd), old);
        AllLogs.Save(folder, new BotNews("Ali", [fresh], null));
        AllLogs.Save(folder, new BotNews("Ali", ["2026-12-24 [11:00:01] Mob vuruldu.\n"], null));
        Assert.Equal(2, EventBook.Read(folder).Bots["Ali"]["2026-12-24"]["Çorap"].Seen);
        Assert.NotNull(JsonSerializer.Deserialize<EventBook>(File.ReadAllText(Path.Combine(folder, EventBook.FileName))));
    }

    [Fact]
    public void An_hour_is_held_against_the_bots_own_usual()
    {
        // A strong bot plays at 10, a weak one at 11: neither hour is better for it.
        Growth Bot(int hour, long exp) => new() { Hours = [.. Enumerable.Range(1, 6).SelectMany(d => new[] { hour, hour + 2 }.Select(h => new GrowthHour { At = Now.Date.AddDays(-d).AddHours(h), Farm = 60, Kills = 500, Exp = exp }))] };
        var table = HourTable.Of([Bot(10, 1000), Bot(11, 10)], h => h.Exp, Now);
        Assert.Equal(1, table.ByHour[10].Ratio!.Value, 3);
        Assert.Equal(1, table.ByHour[11].Ratio!.Value, 3);
        Assert.Null(table.ByHour[3].Ratio);
        var better = new Growth { Hours = [.. Enumerable.Range(1, 6).SelectMany(d => new[] { (10, 100L), (12, 300L) }.Select(h => new GrowthHour { At = Now.Date.AddDays(-d).AddHours(h.Item1), Farm = 60, Kills = 500, Exp = h.Item2 }))] };
        better.Hours.Add(new GrowthHour { At = Now.Date.AddHours(5), Farm = 60, Kills = 20, Exp = 5 }); // stood about: not farmed
        Assert.Equal(1.5, HourTable.Of([better], h => h.Exp, Now).ByHour[12].Ratio!.Value, 3);
        Assert.Equal(0, HourTable.DayOf(new DateTime(2026, 12, 21)));
    }
}
