using SekoBot;
using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

public class WhisperSenderTests
{
    // As read in the game: the "Mesaj" button on the left, two conversations, the text box and "Gönder".
    private static readonly Point Opener = new(95, 216);
    private static readonly DmPerson Seta = new("setaaa", new Rectangle(6, 167, 129, 31));
    private static readonly DmPerson Oxy = new("OxyyGeN", new Rectangle(6, 198, 129, 31));
    private static readonly Rectangle Box = new(139, 298, 214, 16), Send = new(360, 298, 60, 16);

    private static DmLayout Closed => new(false, Opener, [], Rectangle.Empty, Rectangle.Empty, []);
    private static DmLayout Open(params DmShown[] shown) => new(true, Opener, [Seta, Oxy], Box, Send, shown);
    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    private static void AssertPersonClick(IReadOnlyList<BotAction> actions)
    {
        var click = Assert.IsType<ClickAction>(Assert.Single(actions));
        Assert.True(Oxy.Rect.Contains(click.Client));
        Assert.InRange(click.Client.X, 65, 75);
        Assert.InRange(click.Client.Y, 208, 218);
        Assert.Equal(new ClickAction(click.Client, Slow: true), click);
    }

    [Fact]
    public void A_message_window_left_open_is_closed_and_one_written_in_is_left()
    {
        var left = new BotEngine.MessageLeft();
        Assert.False(left.Tick(S(0), true, S(0), front: true));
        Assert.False(left.Tick(S(15), true, S(15), front: true));
        Assert.False(left.Tick(S(25), true, S(3), front: true));   // a key 3 s ago: the user writes
        Assert.True(left.Tick(S(45), true, S(23), front: true));
        left.Again();
        Assert.False(left.Tick(S(46), true, S(24), front: true));  // tried: not again at once
        Assert.False(left.Tick(S(50), false, S(28), front: true));
        // The user busy in another program: what they type there doesn't go to the game.
        Assert.False(left.Tick(S(60), true, S(0), front: false));
        Assert.True(left.Tick(S(81), true, S(0), front: false));
        Assert.False(left.Tick(S(82), true, S(0), front: true));
    }

    [Fact]
    public void Only_closing_presses_the_button_then_escape_and_types_nothing()
    {
        var sender = new WhisperSender();
        var open = Closed with { Open = true };
        sender.CloseOnly(S(0));
        Assert.Equal([new ClickAction(Opener, Slow: true)], sender.Tick(S(0), open));
        Assert.Equal([new ClickAction(Opener, Slow: true)], sender.Tick(S(5), open));
        Assert.Equal([new KeyTapAction(System.Windows.Forms.Keys.Escape)], sender.Tick(S(10), open));
        Assert.True(sender.Active);
        Assert.Empty(sender.Tick(S(15), Closed));
        Assert.False(sender.Active);
    }

    [Fact]
    public void Repeated_text_counts_only_after_another_copy_appears()
    {
        var old = new DmShown("me", "tamam", true);
        var incoming = new DmShown("OxyyGeN", "selam", false);
        var live = Open(incoming, old);
        var sender = new WhisperSender(() => live);
        sender.Start(S(-1), "OxyyGeN", "tamam");
        sender.Tick(S(0), live);
        sender.Tick(S(3), live);
        Assert.IsType<TypeTextAction>(Assert.Single(sender.Tick(S(6), live))).Completion!.SetResult(true);
        var enter = Assert.IsType<KeyTapAction>(Assert.Single(sender.Tick(S(9), live)));
        sender.Tick(S(12), live);
        Assert.False(sender.Sent);
        Assert.True(enter.StillWanted!());
        enter.Completion!.SetResult(true);
        sender.Tick(S(14), live);
        Assert.False(sender.Sent);
        live = Open(incoming, old, old);
        sender.Tick(S(16), live);
        Assert.True(sender.Sent);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_message_in_the_list_behind_the_window_counts_as_sent(bool arrives)
    {
        var incoming = new DmShown("OxyyGeN", "selam", false);
        var first = new Whisper("OxyyGeN", 30, "tamam mı");
        var live = Open(incoming) with { Threads = [new("OxyyGeN", 1, [first])] };
        var sender = new WhisperSender(() => live);
        sender.Start(S(-1), "oxyygen", "tamam");
        sender.Tick(S(0), live);
        sender.Tick(S(3), live);
        Assert.IsType<TypeTextAction>(Assert.Single(sender.Tick(S(6), live))).Completion!.SetResult(true);
        var enter = Assert.IsType<KeyTapAction>(Assert.Single(sender.Tick(S(9), live)));
        Assert.True(enter.StillWanted!());
        enter.Completion!.SetResult(true);
        // Their own new line with the same word isn't ours; the window doesn't draw ours as ours.
        live = live with { Threads = [new("OxyyGeN", 2, [first, new("OxyyGeN", 30, "tamam")])] };
        sender.Tick(S(12), live);
        Assert.False(sender.Sent);
        if (arrives)
            live = live with { Threads = [new("OxyyGeN", 3, [first, new("OxyyGeN", 30, "tamam"), new("KAiZER06", 20, "tamam ")])] };
        for (int i = 14; i < 24; i++)
            sender.Tick(S(i), live);
        Assert.Equal(arrives, sender.Sent);
        Assert.Equal(!arrives, sender.Unsure);
    }

    [Fact]
    public void Delayed_open_click_is_discarded_when_panel_already_opened()
    {
        var bounds = new Rectangle(Opener.X - 8, Opener.Y - 4, 16, 8);
        DmLayout live = Closed with { OpenerBounds = bounds };
        var sender = new WhisperSender(() => live);
        sender.Start(S(-1), "oxyygen", "selam");
        var click = Assert.IsType<ClickAction>(Assert.Single(sender.Tick(S(0), live)));
        Assert.True(click.StillWanted!());
        live = Open() with { OpenerBounds = bounds };
        Assert.False(click.StillWanted!());
    }

    [Fact]
    public void Opening_clicks_stay_inside_the_button_and_stop_after_it_opens()
    {
        var sender = new WhisperSender();
        sender.Start(S(-1), "oxyygen", "selam");
        var bounds = new Rectangle(Opener.X - 9, Opener.Y - 2, 18, 4);
        var closed = Closed with { OpenerBounds = bounds };
        foreach (double time in new[] { 0d, 2d })
        {
            var click = Assert.IsType<ClickAction>(Assert.Single(sender.Tick(S(time), closed)));
            Assert.True(bounds.Contains(click.Client));
            Assert.InRange(click.Client.X, Opener.X - 5, Opener.X + 5);
        }
        AssertPersonClick(sender.Tick(S(4), Open()));
    }

    [Fact]
    public void Opens_the_window_picks_the_player_types_sends_checks_and_closes_it_again()
    {
        var sender = new WhisperSender();
        sender.Start(S(-1), "oxyygen", "selam, birazdan dönerim");
        Assert.Equal([new ClickAction(Opener, Slow: true)], sender.Tick(S(0), Closed));
        AssertPersonClick(sender.Tick(S(2), Open()));      // the conversation
        var focus = Assert.IsType<ClickAction>(Assert.Single(sender.Tick(S(4), Open())));
        Assert.True(Box.Contains(focus.Client));
        Assert.InRange(focus.Client.X, 241, 251);
        Assert.InRange(focus.Client.Y, 301, 311);
        var typed = Assert.IsType<TypeTextAction>(Assert.Single(sender.Tick(S(6), Open())));
        Assert.Equal("selam, birazdan dönerim", typed.Text);
        Assert.Empty(sender.Tick(S(8), Open()));
        typed.Completion!.SetResult(true);
        Assert.Equal([new KeyTapAction(Keys.Enter)], sender.Tick(S(9), Open() with { Send = Rectangle.Empty }));
        // It shows up as ours: close the window (we opened it).
        Assert.Equal([new ClickAction(Opener, Slow: true)], sender.Tick(S(11), Open(new DmShown("KAiZER06", "selam, birazdan dönerim", true))));
        Assert.Empty(sender.Tick(S(13), Closed));
        Assert.False(sender.Active);
        Assert.True(sender.Sent);
        Assert.Null(sender.Problem);
    }

    [Fact]
    public void The_window_is_closed_afterwards_also_when_it_was_already_open()
    {
        var sender = new WhisperSender();
        sender.Start(S(-1), "oxyygen", "tamam");
        sender.Tick(S(0), Open());                                   // the conversation (window already open)
        sender.Tick(S(2), Open());                                   // the text box
        Assert.Single(sender.Tick(S(4), Open())).Completion!.SetResult(true);
        sender.Tick(S(7), Open());                                   // Gönder
        Assert.Equal([new ClickAction(Opener, Slow: true)], sender.Tick(S(9), Open(new DmShown("KAiZER06", "tamam", true))));
        Assert.Equal([new ClickAction(Opener, Slow: true)], sender.Tick(S(11), Open()));      // still open: again
        Assert.Equal([new KeyTapAction(Keys.Escape)], sender.Tick(S(13), Open()));           // then Esc
        Assert.Empty(sender.Tick(S(15), Closed));
        Assert.False(sender.Active);
        Assert.True(sender.Sent);
    }

    [Fact]
    public void Nothing_is_clicked_until_the_keys_let_go_have_arrived_and_the_box_is_emptied_first()
    {
        var sender = new WhisperSender();
        sender.Start(S(0), "oxyygen", "As");
        Assert.Empty(sender.Tick(S(0.5), Closed));                                   // keys still on their way
        Assert.Equal([new ClickAction(Opener, Slow: true)], sender.Tick(S(1), Closed));
        sender.Tick(S(3), Open());
        sender.Tick(S(5), Open());
        var typed = Assert.IsType<TypeTextAction>(Assert.Single(sender.Tick(S(7), Open())));
        Assert.True(typed.ClearFirst);
        typed.Completion!.SetResult(false);
        Assert.DoesNotContain(sender.Tick(S(9), Open()), a => a is KeyTapAction { Key: Keys.Enter });
        Assert.Contains("tamamlanamadı", sender.Problem);
    }

    [Fact]
    public void A_player_without_a_conversation_is_not_written_to()
    {
        var sender = new WhisperSender();
        sender.Start(S(-1), "Bilinmeyen", "merhaba");
        sender.Tick(S(0), Open());
        Assert.False(sender.Sent);
        Assert.Contains("konuşma yok", sender.Problem);
        Assert.DoesNotContain(sender.Tick(S(1), Open()), a => a is TypeTextAction);
    }

    [Theory]
    [InlineData("Ali merhaba nasılsın", "Ali", "merhaba nasılsın")]
    [InlineData("Ali: geliyorum", "Ali", "geliyorum")]
    public void Commands_are_read(string text, string to, string message) =>
        Assert.Equal((to, message), WhisperSender.Parse(text));

    [Fact]
    public void The_player_is_taken_from_the_whisper_notice_answered()
    {
        Assert.Equal("Ali", WhisperSender.WhisperFrom("SekoBot · Mobile2 Global\n💬 Fısıltı — Ali (Sv 40): bot musun?"));
        Assert.Equal("OxyyGeN", WhisperSender.WhisperFrom("💬 Fısıltı — OxyyGeN: yeni mesaj yazdı"));
        Assert.Null(WhisperSender.WhisperFrom("⏹ Bot durdu"));
        Assert.Null(WhisperSender.Parse("Ali"));
    }

    [Fact]
    public void A_new_message_whose_text_cannot_be_read_is_still_told_but_not_our_own_answer()
    {
        var watch = new SocialWatch();
        var p = new BotProfile { NotifyWhispers = true }; // off by default
        var now = new DateTime(2026, 11, 10, 1, 0, 0);
        SocialSnapshot Social(params WhisperThread[] threads) => new("KAiZER06", threads, [], [], [], [], 0, 0);
        watch.Update(Social(new WhisperThread("OxyyGeN", 1, [], 67)), p, 20, now);
        // Read again for a few seconds first (its text may come).
        List<SocialNotice> Reads(int count, int sec) => [.. Enumerable.Range(0, SocialWatch.UnreadMost)
            .SelectMany(i => watch.Update(Social(new WhisperThread("OxyyGeN", count, [], 67)), p, 20, now.AddSeconds(sec + i)))];
        var notice = Assert.Single(Reads(2, 0));
        Assert.Equal("💬 Fısıltı — OxyyGeN (Sv 67): yeni mesaj yazdı (oyunda mesaj penceresinde).", notice.Text);
        watch.ExpectOwn("oxyygen", now);
        Assert.Empty(Reads(3, 20));   // our answer
        Assert.Single(Reads(4, 40)); // their reply
    }
}

public class InstanceTests
{
    [Fact]
    public void The_first_sekobot_keeps_the_old_file_names() =>
        Assert.Equal("profile.json", Instance.FileName("profile", "json"));

    [Fact]
    public void A_game_marked_by_another_sekobot_is_taken_and_ours_is_not()
    {
        uint fake = 4_000_000_000u - (uint)Environment.ProcessId;
        using (new EventWaitHandle(false, EventResetMode.ManualReset, $@"Local\SekoBot-game-{fake}"))
            Assert.True(Instance.GameTaken(fake));       // another SekoBot holds it
        Assert.False(Instance.GameTaken(fake));          // let go
        Instance.TakeGame(fake);
        try { Assert.False(Instance.GameTaken(fake)); }  // ours
        finally { Instance.LeaveGame(); }
    }
}
