using SekoBot.Native;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The game without its server, still showing the world (SekoLast, 2027-01-02 00:47).</summary>
public class LostLineTests
{
    private static readonly DateTime T0 = new(2027, 1, 2, 0, 47, 51);

    /// <summary>Every 2 s as in the window; when it was told first (seconds), null: not.</summary>
    private static double? Told(LostLine line, int from, int to, string server, Func<int, long?> exp, bool playing = true, bool online = true, uint pid = 7)
    {
        for (int s = from; s <= to; s += 2)
            if (line.Tick(T0.AddSeconds(s), pid, playing, server, exp(s), online) != null)
                return s;
        return null;
    }

    [Fact]
    public void A_line_that_fell_is_told_after_a_minute_and_a_half_and_not_over_and_over()
    {
        var line = new LostLine();
        Assert.Null(Told(line, 0, 600, "1.2.3.4", _ => 507140)); // connected: standing still is no fault of the line
        Assert.Equal(602 + LostLine.After.TotalSeconds, Told(line, 602, 900, "", _ => 507140));
        Assert.Null(Told(line, 902, 3600, "", _ => 507140));
    }

    [Fact]
    public void It_counts_as_thrown_out_of_the_game_on_the_ping_page()
    {
        var book = new SekoBot.Bot.LinkBook();
        Assert.True(book.FromLines(["2027-01-02 [00:49:25] " + LostLine.Told + " (92 saniyedir bağlantı yok, EXP değişmiyor) ama giriş ekranına düşmedi."]));
        Assert.Equal(1, Assert.Single(book.Steps).Drops);
    }

    [Fact]
    public void A_change_of_channel_or_experience_still_coming_in_is_no_lost_line()
    {
        var line = new LostLine();
        Told(line, 0, 10, "1.2.3.4", _ => 1);
        Assert.Null(Told(line, 12, 72, "", _ => 1));
        Assert.Null(Told(line, 74, 80, "1.2.3.4", _ => 1));
        Assert.Null(Told(line, 82, 160, "", _ => 1)); // counted anew
        Assert.Null(Told(line, 162, 3000, "", s => s / 60)); // kills still pay: the connection only can't be read
    }

    [Fact]
    public void A_game_whose_line_was_never_seen_waits_longer()
    {
        // PARDUS restarted (an update) beside a game already without its server.
        Assert.Equal(LostLine.AfterUnseen.TotalSeconds, Told(new LostLine(), 0, 3000, "", _ => 5));
    }

    [Fact]
    public void Nothing_without_the_internet_or_while_the_bot_stands()
    {
        var line = new LostLine();
        Told(line, 0, 10, "1.2.3.4", _ => 1);
        Assert.Null(Told(line, 12, 900, "", _ => 1, online: false));
        Assert.Equal(902, Told(line, 902, 1000, "", _ => 1)); // the internet back: at once
        var idle = new LostLine();
        Told(idle, 0, 10, "1.2.3.4", _ => 1);
        Assert.Null(Told(idle, 12, 3000, "", _ => 1, playing: false));
    }
}
