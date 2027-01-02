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

    /// <summary>2027-01-02 12:18: frozen and its line gone, the game doesn't come back: not waited for as long as a change of channel.</summary>
    [Fact]
    public void A_game_that_draws_nothing_either_is_opened_anew_sooner()
    {
        var t = new DateTime(2027, 1, 2, 12, 20, 0);
        TimeSpan? At(LostLine line, int second, string server, bool still) => line.Tick(t.AddSeconds(second), 7, true, server, 100, online: true, still);
        var frozen = new LostLine();
        At(frozen, 0, "1.2.3.4", true);
        At(frozen, 1, "1.2.3.4", true);
        Assert.Null(At(frozen, 5, "", true));
        Assert.Null(At(frozen, 20, "", true));
        Assert.NotNull(At(frozen, 26, "", true));

        var drawing = new LostLine();
        At(drawing, 0, "1.2.3.4", false);
        At(drawing, 1, "1.2.3.4", false);
        Assert.Null(At(drawing, 5, "", false));
        Assert.Null(At(drawing, 60, "", false)); // a change of channel, slow
        Assert.NotNull(At(drawing, 96, "", false));

        var unseen = new LostLine(); // the connection can't be read here: as careful as before
        At(unseen, 0, "", true);
        At(unseen, 1, "", true);
        Assert.Null(At(unseen, 300, "", true));
    }
}
