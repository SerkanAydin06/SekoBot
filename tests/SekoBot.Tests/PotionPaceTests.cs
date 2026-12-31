using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

public class PotionPaceTests
{
    private static TimeSpan Min(double m) => TimeSpan.FromMinutes(m);

    /// <summary>Six potions a minute, from <paramref name="left"/>; when and what was told.</summary>
    private static List<(int Minute, double Lasts)> Drink(PotionPace pace, ref int left, int from, int to)
    {
        var told = new List<(int, double)>();
        for (int s = from * 6; s < to * 6; s++)
            if (pace.Update(Min(s / 6.0), left--) is { } lasts)
                told.Add((s / 6, lasts.TotalMinutes));
        return told;
    }

    [Fact]
    public void Told_once_half_an_hour_before_they_run_out()
    {
        var pace = new PotionPace();
        int left = 300; // 50 minutes
        var (minute, lasts) = Assert.Single(Drink(pace, ref left, 0, 45));
        Assert.InRange(minute, 18, 22);
        Assert.InRange(lasts, 28, 30);
        left += 200; // bought: told again the next time
        Assert.Single(Drink(pace, ref left, 45, 75));
    }

    [Fact]
    public void Potions_sold_or_not_read_are_not_drunk_and_a_fresh_start_says_nothing()
    {
        var pace = new PotionPace();
        for (int m = 0; m < 30; m++)
            Assert.Null(pace.Update(Min(m), m < 15 ? 400 : 100));
        int left = 60;
        Assert.Empty(Drink(new PotionPace(), ref left, 0, 7));
    }
}
