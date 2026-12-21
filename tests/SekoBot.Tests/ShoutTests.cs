using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

public class ShoutTests
{
    [Theory]
    [InlineData("Satılık Büyük Balta+5", "!Satılık Büyük Balta+5")]
    [InlineData("  !satılık   kılıç ", "!satılık kılıç")]
    [InlineData("!!", "")]
    [InlineData("", "")]
    public void The_global_chat_line_gets_one_exclamation_mark(string text, string line) =>
        Assert.Equal(line, BotEngine.ShoutLine(text));

    [Fact]
    public void A_shout_is_due_only_when_on_written_and_its_time_came()
    {
        var p = new BotProfile { MarketShout = true, MarketShoutText = "satılık", MarketShoutSeconds = 40 };
        var now = new DateTime(2026, 12, 21, 12, 0, 0);
        Assert.True(BotEngine.ShoutDue(p, DateTime.MinValue, now));
        Assert.False(BotEngine.ShoutDue(p, now.AddSeconds(-39), now));
        Assert.True(BotEngine.ShoutDue(p, now.AddSeconds(-40), now));
        p.MarketShoutSeconds = 1; // never faster than 15 s
        Assert.False(BotEngine.ShoutDue(p, now.AddSeconds(-10), now));
        p.MarketShout = false;
        Assert.False(BotEngine.ShoutDue(p, DateTime.MinValue, now));
        p.MarketShout = true;
        p.MarketShoutText = " ! ";
        Assert.False(BotEngine.ShoutDue(p, DateTime.MinValue, now));
    }

    [Fact]
    public void Our_shout_is_seen_in_the_chat_however_the_game_draws_it()
    {
        Assert.True(BotEngine.ShoutSeen([new ChatLine(-5, "Ben", 30, "Satılık  Büyük Balta+5")], "!Satılık Büyük Balta+5"));
        Assert.False(BotEngine.ShoutSeen([new ChatLine(-5, "Başka", 30, "Satılık kılıç")], "!Satılık Büyük Balta+5"));
    }

    [Fact]
    public void The_shout_stays_with_this_computer_not_in_the_shared_profile()
    {
        Assert.True(NamedProfiles.Outside(nameof(BotProfile.MarketShout)));
        Assert.True(NamedProfiles.Outside(nameof(BotProfile.MarketShoutText)));
    }
}

public class ShoutLinesTests
{
    [Fact]
    public void Each_line_is_a_message_of_its_own_empty_ones_left_out()
    {
        var lines = BotEngine.ShoutLines("Satılık balta\r\n\r\n !Alınık kılıç \n   \nÜçüncü");
        Assert.Equal(["!Satılık balta", "!Alınık kılıç", "!Üçüncü"], lines);
    }
}
