using System.Diagnostics;
using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

public class FreezeMeterTests
{
    private static long At(double seconds) => (long)((seconds + 1) * Stopwatch.Frequency);

    [Fact]
    public void The_same_picture_again_is_not_a_drawn_one()
    {
        var m = new FreezeMeter();
        var picture = new byte[64 * 20];
        Assert.True(m.Differs(picture, 64));
        Assert.False(m.Differs(picture, 64));
        picture[64 * 4 + 13] = 9;
        Assert.True(m.Differs(picture, 64));
        Assert.False(m.Differs(picture, 64));
    }

    [Fact]
    public void A_game_that_mostly_stands_still_is_heavy()
    {
        var m = new FreezeMeter();
        m.Drawn(At(0));
        for (int minute = 0; minute < 10; minute++)
        {
            m.Drawn(At(minute * 60 + 45));                          // 45 s of each minute
            for (int s = 46; s <= 60; s++)
                m.Drawn(At(minute * 60 + s));
        }
        Assert.InRange(m.Share(TimeSpan.FromMinutes(10), At(600)), 0.7, 0.77);
        Assert.InRange(m.Share(TimeSpan.FromMinutes(10), At(630)), 0.65, 0.8);  // the one going on counts
        Assert.Equal(0, m.Share(TimeSpan.FromMinutes(10), At(2000)));
        TimeSpan Min(int n) => TimeSpan.FromMinutes(n);
        Assert.True(BotEngine.Heavy(0.7, Min(20), Min(90)));
        Assert.False(BotEngine.Heavy(0.2, Min(20), Min(90)));
        Assert.True(BotEngine.Heavy(0.2, Min(20), Min(90), noRoom: true)); // more memory than the computer has: earlier
        Assert.False(BotEngine.Heavy(0.1, Min(20), Min(90), noRoom: true));
        Assert.False(BotEngine.Heavy(0.7, Min(5), Min(90)));
        Assert.False(BotEngine.Heavy(0.7, Min(20), Min(30)));
    }

    [Fact]
    public void Only_a_second_and_more_without_a_picture_counts()
    {
        var m = new FreezeMeter();
        Assert.Equal(0, m.StillMs(At(5)));
        for (int i = 0; i < 20; i++)
            Assert.Null(m.Drawn(At(i * 0.5)));
        Assert.Equal("", m.Take());
        Assert.Null(m.Drawn(At(12.5)));                     // 3 s
        Assert.Equal(20_000, m.Drawn(At(32.5))!.Value, 0);  // a long one
        Assert.Equal(1500, m.StillMs(At(34)), 0);
        Assert.Equal($"oyun 2 kez dondu (toplam 23 sn, en uzunu {20:0.0} sn)", m.Take());
        Assert.Equal("", m.Take());
        // Minutes: the game was closed or put away. Started anew: nothing to compare with.
        Assert.Null(m.Drawn(At(600)));
        m.Restart();
        Assert.Null(m.Drawn(At(620)));
        Assert.Equal("", m.Take());
    }
}
