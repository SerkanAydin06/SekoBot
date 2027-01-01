using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

public class TimeUseTests
{
    [Fact]
    public void Another_character_begins_at_nothing()
    {
        var use = new TimeUse();
        int second = 0;
        void Play(string who, int seconds)
        {
            for (int end = second + seconds; second < end; second++)
            {
                use.Whose(who);
                use.Tick(TimeSpan.FromSeconds(second), TimeUse.Kind.Fight);
            }
        }
        Play("Ali", 121);
        Assert.Equal(2, use.Minutes.Sum(), 2);
        Play("", 60); // the name unread for a moment (a loading screen)
        Play("Ali", 60);
        Assert.Equal(4, use.Minutes.Sum(), 2);
        Play("Veli", 61);
        Assert.Equal(1, use.Minutes.Sum(), 2);
    }

    [Fact]
    public void Every_look_counts_for_what_was_done_and_an_hour_is_told()
    {
        var use = new TimeUse();
        string? told = null;
        for (int s = 0; s <= 3604; s++)
            told ??= use.Tick(TimeSpan.FromSeconds(s), s % 4 == 0 ? TimeUse.Kind.Walk : TimeUse.Kind.Fight);
        Assert.Equal("⏱ Son 1 saatlik farm: dövüş %75, yürüme %25.", told);
        // Stopped or hung: the gap isn't counted.
        use.Pause();
        use.Tick(TimeSpan.FromSeconds(9000), TimeUse.Kind.Loot);
        use.Tick(TimeSpan.FromSeconds(9100), TimeUse.Kind.Loot);
        Assert.Equal(60, use.Minutes.Sum(), 0.2);
    }

    [Theory]
    [InlineData("Mob grubu toplanıyor", "Moving", false, 1)]
    [InlineData("Saldırıyor", "Fighting", false, 0)]
    [InlineData("Eşyanın önünü kapatan mob kesiliyor", "Looting", false, 0)]
    [InlineData("🎁 Özel eşyaya gidiliyor", "Looting", false, 3)]
    [InlineData("Moblar geliyor; yerinde bekleniyor", "Fighting", false, 4)]
    [InlineData("↩ Alana dönülüyor (12 m)", "Moving", false, 2)]
    [InlineData("💰 Satış yapılıyor", "Fighting", true, 5)]
    [InlineData("🗑 Envanterdeki eşyalar atılıyor", "Fighting", true, 6)]
    [InlineData("Can az: moblardan uzaklaşılıyor", "Moving", false, 6)]
    public void The_status_words_say_which(string doing, string phase, bool busy, int kind) =>
        Assert.Equal((TimeUse.Kind)kind, TimeUse.Of(doing, Enum.Parse<BotPhase>(phase), busy));

    [Fact]
    public void The_hours_get_what_was_added_also_after_a_restart()
    {
        var growth = new Growth();
        var at = new DateTime(2026, 12, 24, 10, 30, 0);
        double[] Use(double fight, double walk) => [fight, 0, walk, 0, 0, 0, 0];
        growth.NoteUse(Use(10, 5), at);
        growth.NoteUse(Use(16, 8), at.AddMinutes(10));
        growth.NoteUse(Use(2, 1), at.AddMinutes(40)); // PARDUS started again: from nothing
        growth.NoteUse([1, 2], at);                    // of another version
        Assert.Equal(Use(16, 8), growth.Hours[0].Use);
        Assert.Equal(Use(2, 1), growth.Hours[1].Use);
        var sum = Growth.SumOf(growth.Hours);
        Assert.Equal(18.0 / 27, sum.Share(TimeUse.Kind.Fight)!.Value, 3);
        Assert.Null(Growth.SumOf([new GrowthHour()]).Share(TimeUse.Kind.Fight));
    }
}
