using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

public class MarketLoginTests
{
    [Fact]
    public void Only_the_login_screen_staying_a_few_seconds_counts()
    {
        TimeSpan? since = null;
        bool kicked = false;
        void See(string map, double at) => (since, kicked) = BotEngine.LoginSeen(map, since, TimeSpan.FromSeconds(at));
        See("c1", 0);
        Assert.False(kicked);
        See("loginMain", 1);
        See("loginMain", 4);
        Assert.False(kicked);
        See("c1", 5); // one odd read: counted anew
        See("loginMain", 6);
        See("loginMain", 10);
        Assert.False(kicked);
        See("loginMain", 11);
        Assert.True(kicked);
    }
}
