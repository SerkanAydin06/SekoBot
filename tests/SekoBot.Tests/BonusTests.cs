using SekoBot.Bot;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

public class BonusTests
{
    private const int Punch = 50216;
    private readonly BonusWatch _watch = new();
    private readonly List<string> _told = [];

    private void See(double minute, int exp, int count, double left = 20)
    {
        List<GameEffect> effects = [new(19, "Güçlü beden", null)];
        if (exp > 0)
            effects.Add(new(66, $"EXP +%{exp}", TimeSpan.FromMinutes(left)));
        _told.AddRange(_watch.Tick(TimeSpan.FromMinutes(minute), effects, count > 0 ? Punch : null, v => v == Punch ? count : 0, _ => "Punç"));
    }

    [Fact]
    public void Running_out_is_told_before_and_when_it_happens()
    {
        See(0, 10, 4);
        See(30, 10, 3);
        Assert.Empty(_told);
        See(60, 10, 2);
        See(90, 10, 1);
        Assert.Contains("azaldı: 2 tane", Assert.Single(_told));
        See(120, 10, 0, 30);
        Assert.Single(_told); // one reading may be wrong
        See(121, 10, 0, 29);
        See(122, 10, 0, 28);
        Assert.Equal(2, _told.Count);
        Assert.Contains("Punç bitti; sonuncusunun etkisi 29 dk", _told[1]);
        Assert.Equal("Punç 28 dk · sonuncusu", _watch.Now!.Note);
        See(200, 0, 0);
        Assert.Equal("Punç bitti", _watch.Now!.Note);
        // More bought: told again when those run out.
        See(201, 10, 5);
        See(300, 10, 0);
        See(301, 10, 0);
        Assert.Equal(3, _told.Count(t => t.Contains("bitti") || t.Contains("azaldı")));
    }

    [Fact]
    public void Nothing_is_told_of_an_item_never_seen_working()
    {
        See(0, 0, 3);
        See(1, 0, 0);
        See(5, 0, 0);
        Assert.Empty(_told);
        Assert.Equal("", _watch.Now!.Note);
    }

    [Fact]
    public void A_big_change_of_the_exp_bonus_is_told_a_short_gap_is_not()
    {
        See(0, 10, 9);
        See(1, 60, 9);
        See(1.5, 60, 9);
        Assert.Empty(_told);
        See(2.1, 60, 9);
        Assert.Contains("yükseldi: %10 → %60", Assert.Single(_told));
        // The item used up and used again some minutes later.
        See(30, 0, 9);
        See(35, 0, 9);
        See(35.5, 60, 9);
        See(60, 0, 9);
        Assert.Single(_told);
        See(67.5, 0, 9);
        Assert.Contains("düştü: %60 → %0", _told[^1]);
    }

    [Fact]
    public void The_hours_bonus_is_the_average_of_its_looks()
    {
        var hour = new GrowthHour();
        hour.NoteBonus(10);
        hour.NoteBonus(60);
        hour.NoteBonus(50);
        Assert.Equal(40, hour.Bonus!.Value, 6);
    }

    [Fact]
    public void Pictures_are_spared_only_where_nothing_looks_at_them()
    {
        Assert.Null(BotEngine.PicturePause(false, false, false)); // a shop open: every picture
        Assert.Null(BotEngine.PicturePause(true, true, true)); // GÖRÜNTÜ lives from them
        Assert.Equal(200, BotEngine.PicturePause(false, true, false)!.Value.TotalMilliseconds);
        // Slower than a freeze is noticed by, by far.
        Assert.True(BotEngine.PictureEveryOnWay.TotalMilliseconds * 5 < BotEngine.GameStillMs);
    }
}
