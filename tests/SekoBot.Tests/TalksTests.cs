using SekoBot.Bot;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class TalksTests
{
    private static readonly DateTime Now = new(2026, 12, 25, 12, 0, 0);

    [Fact]
    public void Whispers_and_answers_of_one_player_are_one_talk()
    {
        var talks = new Talks();
        Assert.True(talks.Take("Ali", "2026-12-25 [10:22:21] 💬 Fısıltı — veli (Sv 71): sa", Now));
        Assert.True(talks.Take("Ali", "2026-12-25 [10:22:56] ✉ Mesaj gönderildi: veli ← \"As\"", Now));
        Assert.True(talks.Take("Ali", "2026-12-25 [10:23:00] 💬 Fısıltı — veli (Sv 71): top: var mı", Now));
        Assert.True(talks.Take("Can", "2026-12-25 [10:23:10] 🗣 Yanımızda yazdı — veli (Sv 72): kg", Now));
        Assert.True(talks.Take("Ali", "2026-12-25 [10:24:00] ✉ Mesaj gönderilemedi (veli): gönderildiği görülemedi", Now));
        Assert.True(talks.Take("Ali", "2026-12-25 [10:25:00] ✉ Mesaj yazılıp gönderildi, ama oyunda göründüğü doğrulanamadı: veli ← \"tamam\"", Now));
        var ali = Assert.Single(talks.All, t => t.Bot == "Ali");
        Assert.Equal([TalkKind.Whisper, TalkKind.Sent, TalkKind.Whisper, TalkKind.Failed, TalkKind.Unseen], ali.Lines.Select(l => l.Kind));
        Assert.Equal(["sa", "As", "top: var mı", "gönderildiği görülemedi", "tamam"], ali.Lines.Select(l => l.Text));
        Assert.Equal(71, ali.Level);
        Assert.Equal(TalkKind.Near, Assert.Single(talks.All, t => t.Bot == "Can").Lines[0].Kind);
        Assert.Equal(0, ali.NewSince(new DateTime(2026, 12, 25, 10, 22, 30))); // answered after
        talks.Take("Ali", "2026-12-25 [10:26:00] 💬 Fısıltı — veli (Sv 71): ok", Now);
        Assert.Equal(1, ali.NewSince(new DateTime(2026, 12, 25, 10, 22, 30)));
    }

    [Fact]
    public void The_same_line_twice_the_game_itself_and_old_ones_are_left_out()
    {
        var talks = new Talks();
        const string line = "2026-12-25 [10:22:21] 💬 Fısıltı — veli (Sv 71): sa";
        Assert.True(talks.Take("Ali", line, Now));
        Assert.False(talks.Take("Ali", line, Now));
        Assert.False(talks.Take("Ali", "2026-12-25 [10:22:21] 💬 Fısıltı — SYSTEM: yeni mesaj yazdı (oyunda mesaj penceresinde).", Now));
        Assert.False(talks.Take("Ali", "2026-11-25 [10:22:21] 💬 Fısıltı — can (Sv 7): selam", Now));
        Assert.False(talks.Take("Ali", "2026-12-25 [10:22:21] 💬 can \"bot\" gibi bir şey yazdı (\"bot\"); kanal değiştiriliyor.", Now));
        Assert.Single(talks.All);
    }

    [Fact]
    public void A_line_come_late_stands_at_its_time()
    {
        var talks = new Talks();
        talks.Take("Ali", "2026-12-25 [10:22:21] 💬 Fısıltı — veli: iki", Now);
        talks.Take("Ali", "2026-12-25 [10:20:00] 💬 Fısıltı — veli: bir", Now);
        Assert.Equal(["bir", "iki"], talks.All.Single().Lines.Select(l => l.Text));
    }

    [Fact]
    public void The_logs_are_read_on_from_where_the_last_look_ended()
    {
        string folder = Directory.CreateTempSubdirectory("talks").FullName;
        try
        {
            string log = Path.Combine(folder, "Ali" + AllLogs.LogEnd);
            var now = DateTime.Now;
            string Line(string text) => $"{now:yyyy-MM-dd} [{now:HH:mm:ss}] 💬 Fısıltı — veli: {text}\n";
            File.WriteAllText(log, Line("bir") + Line("yarım")[..20]);
            var talks = new Talks();
            Assert.True(talks.Look(folder, now));
            Assert.Single(talks.All.Single().Lines);
            Assert.False(talks.Look(folder, now));
            File.WriteAllText(log, Line("bir") + Line("yarım") + Line("üç"));
            Assert.True(talks.Look(folder, now));
            Assert.Equal(["bir", "yarım", "üç"], talks.All.Single().Lines.Select(l => l.Text));
            // The log begun anew.
            File.WriteAllText(log, Line("dört"));
            Assert.True(talks.Look(folder, now));
            Assert.Equal(4, talks.All.Single().Lines.Count);

            string marks = Path.Combine(folder, Talks.ReadFile);
            var read = Talks.Marks.Load(marks, now.AddMinutes(-1));
            Assert.Equal(4, read.New(talks.All.Single()));
            read.Read["Ali|veli"] = now.AddSeconds(1);
            read.Save(marks);
            Assert.Equal(0, Talks.Marks.Load(marks, now).New(talks.All.Single()));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void An_answer_waits_till_the_bots_log_tells_of_it()
    {
        var at = new DateTime(2026, 12, 25, 12, 0, 0);
        var wait = new TalksPage.Waiting { At = at, Text = "selam" };
        Assert.False(TalksPage.Arrived(wait, []));
        Assert.False(TalksPage.Arrived(wait, [new(at.AddSeconds(20), TalkKind.Whisper, "selam")]));
        Assert.False(TalksPage.Arrived(wait, [new(at.AddHours(-1), TalkKind.Sent, "selam")]));
        Assert.False(TalksPage.Arrived(wait, [new(at.AddSeconds(-30), TalkKind.Failed, "yazılamadı")]));
        Assert.True(TalksPage.Arrived(wait, [new(at.AddSeconds(-60), TalkKind.Sent, "selam")])); // the machine's clock behind ours
        Assert.True(TalksPage.Arrived(wait, [new(at.AddSeconds(30), TalkKind.Failed, "yazılamadı")]));
    }
}
