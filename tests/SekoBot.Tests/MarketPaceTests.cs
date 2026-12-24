using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

public class MarketPaceTests
{
    [Fact]
    public void Only_the_last_ten_minutes_count()
    {
        var from = new DateTime(2026, 1, 2, 3, 0, 0);
        var pace = new MarketPace();
        Assert.Equal(0, pace.PerMinute(from));
        for (int s = 0; s < 1200; s += 4)                 // 15 a minute for 20 minutes
            pace.Add(from.AddSeconds(s));
        Assert.InRange(pace.PerMinute(from.AddMinutes(20)), 14.8, 15.2);
        for (int s = 1200; s < 1800; s += 20)             // then 3
            pace.Add(from.AddSeconds(s));
        Assert.InRange(pace.PerMinute(from.AddMinutes(30)), 2.9, 3.2);
        Assert.Equal(0, pace.PerMinute(from.AddMinutes(50)));
        pace.Clear();
        pace.Add(from);
        Assert.Equal(0, pace.PerMinute(from.AddSeconds(20))); // too short to say
    }

    [Fact]
    public void A_slow_reading_is_said_so()
    {
        Assert.Equal("🛒 1.234 dükkân · dakikada 4,2 (yavaş) · 3 kelepir · 1 aranan", new ShopNote(2, 1234, 4.2, 3, 1).Line);
        Assert.Equal("🛒 5 dükkân · 0 kelepir · 0 aranan", new ShopNote(1, 5, 0, 0, 0).Line);
        Assert.False(new ShopNote(1, 5, 0, 0, 0).IsSlow);
        Assert.False(new ShopNote(1, 5, 12, 0, 0).IsSlow);
    }
}
