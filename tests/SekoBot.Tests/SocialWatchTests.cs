using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Memory;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

public class SocialWatchTests
{
    private static readonly DateTime Now = new(2026, 11, 9, 21, 30, 0);

    private static SocialSnapshot Social(WhisperThread[]? whispers = null, PlayerRequest[]? requests = null, ChatLine[]? chat = null,
        GameEvent[]? events = null, int stat = 0, GameQuestion[]? questions = null) =>
        new("KAiZER06", whispers ?? [], requests ?? [], questions ?? [], chat ?? [], events ?? [], stat, 0);

    [Fact]
    public void Only_new_private_messages_from_others_are_told()
    {
        var watch = new SocialWatch();
        var p = new BotProfile { NotifyWhispers = true, NotifyRequests = true, NotifyEvents = true, NotifyPoints = true, NotifyDrops = true, NotifyLevelUp = true, NotifySells = true }; // the notices on (off by default)
        // Already there when the bot started: not told.
        Assert.Empty(watch.Update(Social([new("Ali", 2, [new("Ali", 40, "eski mesaj"), new("KAiZER06", 20, "cevap")])]), p, 20, Now));
        var notices = watch.Update(Social([new("Ali", 4, [new("Ali", 40, "eski mesaj"), new("KAiZER06", 20, "cevap"),
            new("Ali", 40, "bot musun?"), new("KAiZER06", 20, "yok")]), new("Veli", 1, [new("Veli", 55, "selam")])]), p, 20, Now);
        Assert.Equal(["💬 Fısıltı — Ali (Sv 40): bot musun?", "💬 Fısıltı — Veli (Sv 55): selam"], notices.Select(n => n.Text));
        Assert.All(notices, n => Assert.True(n.Urgent));
        Assert.Empty(watch.Update(Social([new("Ali", 4, []), new("Veli", 1, [])]), p, 20, Now));   // nothing new
    }

    [Fact]
    public void What_a_player_beside_us_in_the_farm_writes_is_told()
    {
        var watch = new SocialWatch();
        var p = new BotProfile { NotifyMentions = true };
        ChatLine Line(string text, int sender = 7) => new(sender, "Veli", 30, text);
        watch.Update(Social(), p, 20, Now, farming: true);
        Assert.Equal("🗣 Yanımızda yazdı — Veli (Sv 30): KESME", Assert.Single(watch.Update(Social(chat: [Line("KESME")]), p, 20, Now, farming: true)).Text);
        Assert.Equal("Veli", WhisperSender.WhisperFrom("🗣 Yanımızda yazdı — Veli (Sv 30): KESME"));
        Assert.Empty(watch.Update(Social(chat: [Line("SATILIR", -5)]), p, 20, Now, farming: true)); // a shout
        Assert.Empty(watch.Update(Social(chat: [Line("selam")]), p, 20, Now)); // in town
        Assert.Equal(2, watch.Update(Social(chat: [Line("a"), Line("b"), Line("c")]), p, 20, Now, farming: true).Count);
        watch.Update(Social(), p, 20, Now.AddMinutes(10), farming: true);
        Assert.Single(watch.Update(Social(chat: [Line("d")]), p, 20, Now.AddMinutes(11), farming: true));
    }

    private static Whisper Level(int n) => new("SYSTEM", 0, $"Seviye Atladın! Tebrikler! Karakterin {n}. seviyeye ulaştı.");

    [Fact]
    public void The_game_loading_its_old_messages_again_is_not_told()
    {
        // 2026-12-20 08:13, 08:30, 08:45: at the vendor all old level ups came again, one of them half read or broken.
        var watch = new SocialWatch();
        var p = new BotProfile { NotifyWhispers = true };
        Whisper[] all = [Level(17), Level(18), Level(19), Level(20), Level(21)];
        Assert.Empty(watch.Update(Social([new("SYSTEM", 4, all[..4])]), p, 20, Now));
        Assert.Contains("21. seviye", Assert.Single(watch.Update(Social([new("SYSTEM", 5, all)]), p, 21, Now)).Text);
        Assert.Empty(watch.Update(Social([new("SYSTEM", 0, [])]), p, 21, Now));
        Assert.Empty(watch.Update(Social([new("SYSTEM", 5, [all[0], new("SYSTEM", 0, "Tebrikler! Karakterin 18. seviyeye ulaştı."),
            all[2], all[3], new("SYSTEM", 0, "Seviye Atladın!")])]), p, 21, Now));
        // With a bare text number in it: waited for, then nothing new.
        watch.Update(Social([new("SYSTEM", 0, [])]), p, 21, Now);
        for (int i = 0; i < 10; i++)
            Assert.Empty(watch.Update(Social([new("SYSTEM", 5, [all[0], all[1], new("SYSTEM", 0, "100510"), all[3], all[4]])]), p, 21, Now));
        // The next level is told as ever.
        Assert.Contains("22. seviye", Assert.Single(watch.Update(Social([new("SYSTEM", 6, [.. all[1..], Level(22)])]), p, 22, Now)).Text);
    }

    [Fact]
    public void The_games_old_messages_loaded_later_are_not_told()
    {
        // 2026-12-24 03:22: hours after the start the empty list filled with five old level ups.
        var watch = new SocialWatch();
        var p = new BotProfile { NotifyWhispers = true };
        Whisper[] all = [Level(23), Level(24), Level(25), Level(26), Level(27)];
        Assert.Empty(watch.Update(Social([new("SYSTEM", 0, [])]), p, 27, Now));
        Assert.Empty(watch.Update(Social([new("SYSTEM", 5, all)]), p, 27, Now));
        Assert.Contains("28. seviye", Assert.Single(watch.Update(Social([new("SYSTEM", 6, [.. all[1..], Level(28)])]), p, 28, Now)).Text);
    }

    [Fact]
    public void The_games_old_messages_are_known_with_its_name_read_half()
    {
        // 2026-12-24 04:14: the conversation came up as "SYS", its first message too; all five were told.
        var watch = new SocialWatch();
        var p = new BotProfile { NotifyWhispers = true };
        watch.Update(Social(), p, 27, Now);
        Assert.Empty(watch.Update(Social([new("SYS", 5, [Level(23) with { From = "SYS" }, Level(24), Level(25), Level(26), Level(27)])]), p, 27, Now));
    }

    [Fact]
    public void An_old_message_coming_up_again_after_a_restart_is_only_written_in_the_log()
    {
        // 2026-12-24 12:37: nine minutes after an update a message of 11:12 came again as a new one.
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            var p = new BotProfile { NotifyWhispers = true };
            var before = new SocialWatch();
            before.Update(Social(), p, 20, Now);
            Assert.True(Assert.Single(before.Update(Social([new("Ali", 1, [new("Ali", 51, "90 yazsan satarsın")])]), p, 20, Now)).Send);
            before.Told.Save(path, Now);

            var watch = new SocialWatch();
            watch.Told.Load(path);
            var later = Now.AddMinutes(85);
            watch.Update(Social(), p, 20, later);
            var told = Assert.Single(watch.Update(Social([new("Ali", 1, [new("Ali", 51, "90 yazsan satarsın")])]), p, 20, later));
            Assert.False(told.Send);
            Assert.StartsWith("↩", told.Text);
            // Something else is told, a short word again too, and the same words the day after.
            Assert.True(Assert.Single(watch.Update(Social([new("Ali", 2, [new("Ali", 51, "90 yazsan satarsın"), new("Ali", 51, "ok")])]), p, 20, later)).Send);
            Assert.True(Assert.Single(watch.Update(Social([new("Ali", 3, [new("Ali", 51, "ok"), new("Ali", 51, "ok")])]), p, 20, later)).Send);
            var tomorrow = later.AddHours(25);
            watch.Update(Social([new("Ali", 3, [])]), p, 20, tomorrow);
            Assert.True(Assert.Single(watch.Update(Social([new("Ali", 4, [new("Ali", 51, "90 yazsan satarsın")])]), p, 20, tomorrow)).Send);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void What_came_while_the_bot_stood_is_not_told_at_its_start()
    {
        // 2026-12-24 11:57: the market bot started after 42 minutes told three messages the user had answered long ago.
        var watch = new SocialWatch();
        var p = new BotProfile { NotifyWhispers = true };
        watch.Update(Social([new("Ali", 1, [new("Ali", 44, "kaç tane var")])]), p, 20, Now);
        Whisper[] all = [new("Ali", 44, "kaç tane var"), new("Ali", 44, "41 tane alayım knk"), new("Ali", 44, "geliyon mu")];
        Assert.Empty(watch.Update(Social([new("Ali", 3, all), new("Veli", 1, [new("Veli", 5, "selam")])]), p, 20, Now.AddMinutes(42)));
        Assert.Single(watch.Update(Social([new("Ali", 4, [.. all, new("Ali", 44, "?")])]), p, 20, Now.AddMinutes(42.1)));
    }

    [Fact]
    public void A_level_up_is_only_in_the_log_and_told_once_ever()
    {
        var watch = new SocialWatch();
        var p = new BotProfile { NotifyWhispers = true };
        watch.Update(Social(), p, 26, Now);
        Assert.False(Assert.Single(watch.Update(Social([new("SYSTEM", 1, [Level(26)])]), p, 26, Now)).Send);
        watch.Update(Social([new("SYSTEM", 0, [])]), p, 26, Now.AddDays(2));
        Assert.StartsWith("↩", Assert.Single(watch.Update(Social([new("SYSTEM", 1, [Level(26)])]), p, 26, Now.AddDays(2))).Text);
        Assert.True(Assert.Single(watch.Update(Social([new("SYSTEM", 2, [Level(26), new("SYSTEM", 0, "Eşyan satıldı.")])]), p, 26, Now.AddDays(2))).Send);
    }

    [Fact]
    public void That_someone_is_offline_goes_out_only_after_our_own_message()
    {
        var watch = new SocialWatch();
        var p = new BotProfile { NotifyWhispers = true };
        watch.Update(Social(), p, 20, Now);
        Assert.False(Assert.Single(watch.Update(Social([new("Ali", 1, [new(" ", 0, "Ali çevrimiçi değil.")])]), p, 20, Now)).Send);
        watch.ExpectOwn("Veli", Now);
        Assert.True(Assert.Single(watch.Update(Social([new("Veli", 1, [new(" ", 0, "Veli çevrimiçi değil.")])]), p, 20, Now)).Send);
    }

    [Fact]
    public void A_message_not_readable_yet_is_read_again()
    {
        var watch = new SocialWatch();
        var p = new BotProfile { NotifyWhispers = true };
        watch.Update(Social(), p, 20, Now);
        Assert.Empty(watch.Update(Social([new("Ali", 1, [new("Ali", 40, "\u2B80\u0007\uE000")])]), p, 20, Now));
        Assert.Equal("💬 Fısıltı — Ali (Sv 40): selam", Assert.Single(watch.Update(Social([new("Ali", 1, [new("Ali", 40, "selam")])]), p, 20, Now)).Text);
        // The same word again is a new message.
        Assert.Single(watch.Update(Social([new("Ali", 2, [new("Ali", 40, "selam"), new("Ali", 40, "selam")])]), p, 20, Now));
        // Never readable: told without its text, once.
        var told = Enumerable.Range(0, 10).SelectMany(_ => watch.Update(Social([new("Ali", 3, [])]), p, 20, Now)).ToList();
        Assert.Contains("yeni mesaj yazdı", Assert.Single(told).Text);
        Assert.True(SocialWatch.Readable("naber 😀 çğşİ ok?"));
    }

    [Fact]
    public async Task A_notice_waits_hours_for_the_line_and_then_says_when_it_was()
    {
        int sent = 0, told = 0;
        var waited = TimeSpan.Zero;
        Assert.Null(await SekoBot.Update.TelegramNotifier.SurelyAsync(() => Task.FromResult(waited < TimeSpan.FromHours(3) ? "Telegram'a ulaşılamadı: yok" : null),
            pause => { waited += pause; sent++; return Task.CompletedTask; }, waiting: _ => told++));
        Assert.Equal(1, told);
        sent = 0;
        Assert.NotNull(await SekoBot.Update.TelegramNotifier.SurelyAsync(() => Task.FromResult<string?>("Telegram'a ulaşılamadı: yok"),
            _ => { sent++; return Task.CompletedTask; }, SekoBot.Update.TelegramNotifier.FewTries));
        Assert.Equal(SekoBot.Update.TelegramNotifier.FewTries, sent);
        var at = new DateTime(2027, 1, 2, 11, 51, 0);
        Assert.Equal("Öldü", SekoBot.Update.TelegramNotifier.Late("Öldü", at, at.AddMinutes(1)));
        Assert.Contains("11:51", SekoBot.Update.TelegramNotifier.Late("Öldü", at, at.AddMinutes(30)));
        Assert.Contains("02.01 11:51", SekoBot.Update.TelegramNotifier.Late("Öldü", at, at.AddHours(13)));
    }

    [Theory]
    [InlineData(false, false, 1, true)] // in the farm, one beside us
    [InlineData(true, false, 1, false)] // the town
    [InlineData(false, true, 1, false)] // on the way, or at the merchant's after a death
    [InlineData(false, false, 12, false)] // a crowd
    public void Only_what_can_be_meant_for_us_is_told(bool town, bool away, int near, bool told) => Assert.Equal(told, BotEngine.MeantForUs(town, away, near));

    [Fact]
    public async Task A_notice_that_did_not_go_out_is_sent_again()
    {
        int sent = 0;
        Assert.Null(await SekoBot.Update.TelegramNotifier.SurelyAsync(() => Task.FromResult(++sent < 3 ? "Telegram'a ulaşılamadı: yok" : null), _ => Task.CompletedTask));
        Assert.Equal(3, sent);
        sent = 0;
        Assert.NotNull(await SekoBot.Update.TelegramNotifier.SurelyAsync(() => { sent++; return Task.FromResult<string?>("Telegram bot anahtarını kabul etmedi"); }, _ => Task.CompletedTask));
        Assert.Equal(1, sent);
    }

    [Fact]
    public void Requests_and_questions_are_told_once_while_they_last()
    {
        var watch = new SocialWatch();
        var p = new BotProfile { NotifyWhispers = true, NotifyRequests = true, NotifyEvents = true, NotifyPoints = true, NotifyDrops = true, NotifyLevelUp = true, NotifySells = true }; // the notices on (off by default)
        watch.Update(Social(), p, 20, Now);
        var trade = new PlayerRequest(RequestKind.Trade, "Deniz", 33);
        Assert.Equal("🤝 Takas isteği: Deniz (Sv 33)", Assert.Single(watch.Update(Social(requests: [trade]), p, 20, Now)).Text);
        Assert.Empty(watch.Update(Social(requests: [trade]), p, 20, Now));
        watch.Update(Social(), p, 20, Now);                                                     // gone
        Assert.Single(watch.Update(Social(requests: [trade]), p, 20, Now));                     // asked again
        Assert.Contains("Oyun soruyor", Assert.Single(watch.Update(Social(questions: [new(7, "Gruba katılmak ister misin?")]), p, 20, Now)).Text);
        p.NotifyRequests = false;
        Assert.Empty(watch.Update(Social(requests: [new(RequestKind.Party, "Ece", 10)]), p, 20, Now));
    }

    [Fact]
    public void Our_name_or_a_gm_in_the_chat_is_told()
    {
        var watch = new SocialWatch();
        var p = new BotProfile { NotifyWhispers = true, NotifyRequests = true, NotifyEvents = true, NotifyPoints = true, NotifyDrops = true, NotifyLevelUp = true, NotifySells = true }; // the notices on (off by default)
        watch.Update(Social(), p, 20, Now);
        ChatLine[] chat =
        [
            new(-5, "Rynox", 55, "! diller günahkar"),
            new(12, "Mert", 30, "kaizer burada mısın"),
            new(-1, "", 0, "27 Yang Kazandın."),
            new(13, "KAiZER06", 20, "KAiZER06 burada"),           // our own line
            new(14, "[GM]Mira", 99, "Merhaba"),
            new(15, "Ece", 30, "bukaizerbeyden"),                 // inside another word: not us
        ];
        var notices = watch.Update(Social(chat: chat), p, 20, Now).Select(n => n.Text).ToList();
        Assert.Equal(["📣 Sohbette adın geçti — Mert (Sv 30): kaizer burada mısın", "⚠ GM sohbette yazdı — [GM]Mira: Merhaba"], notices);
    }

    [Fact]
    public void A_drop_event_for_our_level_is_told_and_its_item_picked_up()
    {
        var watch = new SocialWatch();
        var p = new BotProfile { NotifyWhispers = true, NotifyRequests = true, NotifyEvents = true, NotifyPoints = true, NotifyDrops = true, NotifyLevelUp = true, NotifySells = true }; // the notices on (off by default)
        GameEvent[] events =
        [
            new(1, 39028, 30, 30, true, Now.AddMinutes(-30), Now.AddMinutes(30)),   // level 30+: not for a level 20
            new(2, 33028, 500, 1, false, Now.AddMinutes(-10), Now.AddMinutes(50)),  // going on (by the clock)
            new(3, 50266, 500, 1, false, Now.AddMinutes(30), Now.AddMinutes(90)),   // later
        ];
        var notices = watch.Update(Social(events: events), p, 20, Now);
        Assert.Equal([33028], watch.ActiveEvents.Select(e => e.Item));
        Assert.Contains("Etkinlik", Assert.Single(notices).Text);
        Assert.Empty(watch.Update(Social(events: events), p, 20, Now));             // told once
        // Every event's reward is picked up, also later ones and those above our level.
        Assert.Equal([33028, 39028, 50266], watch.EventItems.Order());

        Loot.EventItems = [33028];
        try
        {
            Assert.True(BotEngine.AlwaysLoot(33028, p));
            p.EventLoot = false;
            Assert.False(BotEngine.AlwaysLoot(33028, p));
        }
        finally { Loot.EventItems = []; }
    }

    [Fact]
    public void Points_to_spend_are_told_when_they_grow()
    {
        var watch = new SocialWatch();
        var p = new BotProfile { NotifyWhispers = true, NotifyRequests = true, NotifyEvents = true, NotifyPoints = true, NotifyDrops = true, NotifyLevelUp = true, NotifySells = true }; // the notices on (off by default)
        Assert.Empty(watch.Update(Social(), p, 20, Now));
        Assert.Contains("3 statü", Assert.Single(watch.Update(Social(stat: 3), p, 21, Now)).Text);
        Assert.Empty(watch.Update(Social(stat: 3), p, 21, Now));
        Assert.Empty(watch.Update(Social(stat: 0), p, 21, Now));
    }
}

public class StunTests
{
    [Fact]
    public void Stunned_the_brain_waits_without_pressing_anything()
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        var center = new Point(960, 540);
        var actions = new List<BotAction>();
        for (double t = 0; t < 3000; t += 100)
            actions.AddRange(brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), 1920, 1080, 1, 1, 0, 1)
            {
                Stunned = true, Walking = false, MobCandidates = [new Point(center.X + 300, center.Y)],
            }));
        Assert.DoesNotContain(actions, a => a is KeyDownAction or KeyTapAction or MouseDragAction or ClickAction);
    }
}
