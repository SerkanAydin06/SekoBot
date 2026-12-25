using SekoBot.Bot;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class BotWatchTests
{
    private static readonly DateTime T0 = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
    private readonly BotWatch _watch = new();
    private string _stopped = "";

    private static BotCard Card(int kills = 0, bool running = true, string mode = "Farm", string now = "Saldırıyor") =>
        new("A", 30, now, Tone.Green, running, 1, 1, 10, 100, 100, kills, kills * 10L, 0, 0, "", Mode: mode);

    /// <summary>Looked at every minute up to and with <paramref name="to"/>; everything told.</summary>
    private List<string> Run(int from, int to, Func<int, (BotCard Card, int SeenAt)?> at)
    {
        var told = new List<string>();
        for (int m = from; m <= to; m++)
            told.AddRange(_watch.Tick(at(m) is var (card, seen) ? [new("A", card, T0.AddMinutes(seen), () => _stopped)] : [], T0.AddMinutes(m)));
        return told;
    }

    [Fact]
    public void One_working_well_is_not_told_of() => Assert.Empty(Run(0, 120, m => (Card(m), m)));

    [Fact]
    public void One_gone_silent_is_told_once_and_again_when_it_is_back()
    {
        Assert.Empty(Run(0, 5, m => (Card(m), m)));
        var told = Assert.Single(Run(6, 60, _ => (Card(5), 5)));
        Assert.StartsWith("⚠ Bottan haber gelmiyor: A", told, StringComparison.Ordinal);
        Assert.StartsWith("✅ A yeniden çalışıyor", Assert.Single(Run(61, 70, m => (Card(m), m))), StringComparison.Ordinal);
    }

    [Fact]
    public void One_off_all_along_or_stopped_before_it_went_is_not_missed()
    {
        Assert.Empty(Run(0, 60, _ => (Card(5), -60)));
        _stopped = "kullanıcı durdurdu";
        Assert.Empty(Run(61, 90, m => (Card(5, running: false, now: "Durdu"), m)));
        Assert.Empty(Run(91, 130, _ => (Card(5, running: false, now: "Durdu"), 90)));
    }

    [Fact]
    public void Farming_without_a_kill_is_told()
    {
        var told = Assert.Single(Run(0, 40, m => (Card(Math.Min(m, 10), now: "Alana dönülüyor"), m)));
        Assert.Contains("15 dakikadır hiç mob kesmedi", told, StringComparison.Ordinal);
        Assert.Contains("Alana dönülüyor", told, StringComparison.Ordinal);
    }

    [Fact]
    public void Stopped_by_the_user_or_resting_is_nothing_stopped_by_itself_is()
    {
        Run(0, 5, m => (Card(m), m));
        Assert.Empty(Run(6, 40, m => (Card(5, running: false, now: "☕ Çıkış molası: 5 dk sonra"), m)));
        _stopped = "güncelleme için durduruldu";
        Assert.Contains("güncelleme için durduruldu", Assert.Single(Run(41, 60, m => (Card(5, running: false, now: "Hazır"), m))), StringComparison.Ordinal);
        Run(61, 65, m => (Card(m), m));
        _stopped = "F11 ile durduruldu";
        Assert.Empty(Run(66, 100, m => (Card(65, running: false, now: "Hazır"), m)));
    }

    [Fact]
    public void After_this_computer_slept_the_bots_get_time_to_tell()
    {
        Run(0, 5, m => (Card(m), m));
        Assert.Empty(Run(300, 305, _ => (Card(5), 5)));
        Assert.Empty(Run(306, 330, m => (Card(m), m)));
    }

    [Fact]
    public void The_reason_is_read_from_the_log() =>
        Assert.Equal("karakter sıkıştı", BotWatch.WhyStopped(["2026-12-24 [10:00:00] Bot durdu: başka", "2026-12-24 [10:10:00] Bot durdu: karakter sıkıştı", "x"]));
}

public class DeathNoteTests
{
    [Fact]
    public void Which_mobs_were_on_us_is_told_and_an_old_note_without_them_still_reads()
    {
        var r = new DeathRecorder();
        for (int i = 0; i < 10; i++)
            r.Tick(TimeSpan.FromSeconds(i), false, 1 - i * 0.1, 6, 0, 50, false, "", "c3", 30, () => "", () => "6× Kurt");
        r.Tick(TimeSpan.FromSeconds(10), true, 0, 0, 0, 50, false, "", "c3", 30, () => "", () => "6× Kurt");
        var died = r.Tick(TimeSpan.FromSeconds(20), true, 0, 0, 0, 50, false, "", "c3", 30, () => "");
        Assert.Equal("6× Kurt", died!.By);
        Assert.Contains("Saldıranlar: 6× Kurt.", DeathStory.Of(died).Facts);
        var old = System.Text.Json.JsonSerializer.Deserialize<DeathNote>("{\"At\":\"2026-12-24T01:00:00\",\"Map\":\"c3\",\"Level\":3,\"Killer\":\"\",\"Doing\":\"\",\"Marks\":[[0,0,3,0,5,0]]}");
        Assert.Null(old!.By);
        Assert.DoesNotContain(DeathStory.Of(old).Facts, f => f.StartsWith("Saldıranlar", StringComparison.Ordinal));
    }

    private static DeathNote? Die(DeathRecorder r, Func<double, double> hp, Func<double, int> mobs, Func<double, int> potions, double away = 99, string killer = "", string doing = "")
    {
        DeathNote? note = null;
        for (double s = 0; s < 60; s += 0.1)
            note ??= r.Tick(TimeSpan.FromSeconds(s), s >= 50, s >= 50 ? 0 : hp(s), mobs(s), 0, potions(s), s >= away, doing, "c2", 30, () => killer);
        return note;
    }

    [Fact]
    public void A_death_keeps_its_last_half_minute_and_says_why()
    {
        var note = Die(new(), s => s < 42 ? 1 : 1 - (s - 42) / 8, s => s < 42 ? 2 : 11, s => s < 47 ? 100 : 99, away: 49);
        Assert.NotNull(note);
        Assert.InRange(note.Marks[0][DeathNote.Ago], 280, 300);
        Assert.InRange(note.Marks.Length, 55, 62);
        var told = DeathStory.Of(note);
        Assert.Equal(DeathStory.Cause.Crowd, told.Cause);
        Assert.Equal((11, 1, 99), (told.MostMobs, told.Drunk, told.PotionsLeft));
        Assert.InRange(told.FellIn!.Value, 4.3, 5.3);
        Assert.InRange(told.AwayHp!.Value, 5, 14);
    }

    [Fact]
    public void A_death_beside_a_player_with_hardly_a_mob_was_the_player()
    {
        // 2026-12-25 01:43: nine mobs on us nine seconds before, none at the end; the game named no one.
        int[][] marks = [[90, 100, 9, 1, 953, 0], [67, 97, 3, 1, 953, 0], [46, 100, 0, 1, 953, 0], [24, 60, 1, 1, 953, 0], [13, 15, 0, 1, 952, 0], [0, 0, 0, 1, 952, 0]];
        var told = DeathStory.Of(new(DateTime.Now, "c3", 28, "", "", marks));
        Assert.Equal((DeathStory.Cause.Player, 1, 1), (told.Cause, told.MostMobs, told.Drunk));
        foreach (var m in marks) m[DeathNote.Players] = 0;
        Assert.Equal(DeathStory.Cause.Fast, DeathStory.Of(new(DateTime.Now, "c3", 28, "", "", marks)).Cause);
    }

    [Fact]
    public void Potions_just_pressed_are_taken_off_the_bags_old_count()
    {
        var t = new PotionTally();
        Assert.Equal([953, 952, 951, 951, 950, null, 1], new int?[] { t.Left(953, 8), t.Left(953, 9), t.Left(953, 10), t.Left(951, 10), t.Left(951, 11), t.Left(null, 11), t.Left(1, 11) });
        Assert.Equal(0, t.Left(0, 12));
        Assert.False(SekoBot.Memory.ChannelBox.Real(1140244872));
        Assert.True(SekoBot.Memory.ChannelBox.Real(5));
    }

    [Fact]
    public void Each_cause_is_told_apart()
    {
        DeathStory.Cause Of(DeathNote? n) => DeathStory.Of(n!).Cause;
        double Slow(double s) => s < 30 ? 1 : 1 - (s - 30) / 20;
        Assert.Equal(DeathStory.Cause.Player, Of(Die(new(), Slow, _ => 3, _ => 50, killer: "Biri")));
        Assert.Equal(DeathStory.Cause.NoPotions, Of(Die(new(), Slow, _ => 3, _ => 0)));
        Assert.Equal(DeathStory.Cause.NoDrink, Of(Die(new(), Slow, _ => 3, _ => 50)));
        Assert.Equal(DeathStory.Cause.LateAway, Of(Die(new(), Slow, _ => 3, s => 90 - (int)s, away: 48)));
        Assert.Equal("Satış yolunda öldü", DeathStory.Of(Die(new(), Slow, _ => 3, s => 90 - (int)s, doing: "satış yolunda")!).Title);
        Assert.Equal(DeathStory.Cause.Fast, Of(Die(new(), s => s < 48 ? 1 : 0.2, _ => 3, _ => 50)));
    }

    [Fact]
    public void Old_deaths_are_read_from_the_log()
    {
        var all = new List<DeathNote>();
        DeathBook.FromLines(
        [
            "2026-12-24 [00:05:05] Karakter öldü; \"Burada yeniden başla\" bekleniyor.",
            "2026-12-24 [08:44:10] ⚔ Karakter oyuncu tarafından öldürüldü (öldüren: Biri (bizi hedef almıştı)); hemen dirilmiyor.",
            "2026-12-24 [08:44:10] Karakter öldü; \"Burada yeniden başla\" bekleniyor.",
            "2026-12-24 [09:44:10] ⚔ Karakter oyuncu tarafından öldürüldü (öldüren kesin bilinmiyor; yakında 2 oyuncu vardı); hemen dirilmiyor.",
            "2026-12-24 [09:44:10] Karakter öldü; \"Burada yeniden başla\" bekleniyor.",
            "2026-12-24 [09:44:12] ⚔ Oyun bildirdi: öldüren Oteki.",
        ], all);
        Assert.Equal(["", "Biri", "Oteki"], all.Select(d => d.Killer));
    }

    [Fact]
    public void A_death_told_again_and_again_is_kept_once()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var card = new BotCard("A", 30, "", Tone.Green, true, 1, 1, 1, 1, 1, 0, 0, 0, 1, "", Death: Die(new(), _ => 0.5, _ => 3, _ => 50));
            AllLogs.Save(folder, new BotNews("A", [], card));
            AllLogs.Save(folder, new BotNews("A", [], card));
            Assert.Single(DeathBook.All(folder));
            Assert.Null(BotLogReader.CardOf(folder, "A")!.Value.Card.Death);
        }
        finally { Directory.Delete(folder, true); }
    }
}

public class SellListTests
{
    private static Wealth.Line Line(string name, int count, double price, Wealth.From from = Wealth.From.Sold, bool worn = false, string bonuses = "") => new(name, bonuses, name.Length, count, worn, price, from);

    [Fact]
    public void Everybody_s_bag_together_only_what_the_market_pays_for()
    {
        var rows = SellList.Of(
        [
            new("Ali", default, 0, [Line("Leylak", 3, 50_000), Line("Kolye", 1, 90_000, worn: true), Line("Balta", 1, 40_000, Wealth.From.Shop), Line("Ot", 1, 500)], null),
            new("Veli", default, 0, [Line("Leylak", 5, 50_000)], null),
        ], new Dictionary<string, SaleGuide.Row>(), new Dictionary<string, ItemStats>(), _ => false);
        var row = Assert.Single(rows);
        Assert.Equal(("Leylak", 8, "Veli 5, Ali 3", 400_000.0), (row.Name, row.Count, row.Who, row.Worth));
        Assert.Null(row.PerDay);
    }
}

public class MarketAnswerTests
{
    private static MarketListing Sale(string name, long price, string bonuses = "", string owner = "Biri") => new(name, 1, price, price, bonuses, 1, owner, 0, 0, new DateTime(2026, 12, 24, 11, 0, 0));

    [Fact]
    public void Who_sells_it_the_cheapest_first()
    {
        var search = new ItemSearch([Sale("Dolunay Kılıcı+8", 3_000_000), Sale("Dolunay Kılıcı+8", 2_000_000, owner: "Ucuzcu"), Sale("İnci", 5)]);
        string text = MarketAnswers.Search(search, new Dictionary<string, ItemStats>(), "dolunay +8", new DateTime(2026, 12, 24, 12, 30, 0));
        Assert.StartsWith("🔎 dolunay +8 · 2 satış", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf("Ucuzcu", StringComparison.Ordinal) < text.IndexOf("Biri", StringComparison.Ordinal));
        Assert.Contains("1 sa önce okundu", text, StringComparison.Ordinal);
        Assert.Contains("satan yok", MarketAnswers.Search(search, new Dictionary<string, ItemStats>(), "yokböyle", default), StringComparison.Ordinal);
        Assert.Equal("dolunay +8", MarketAnswers.Words("/ara  dolunay +8"));
        Assert.Equal("Dolunay Kılıcı+8", MarketAnswers.Pick(search, "dolunay"));
    }
}
