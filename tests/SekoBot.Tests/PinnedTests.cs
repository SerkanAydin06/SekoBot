using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class PinnedTests
{
    private const string Stop = "2026-12-23 [04:54:00] Bot durdu: karakter sıkıştı: 2 dakikadır aynı yerden çıkamıyor (c2, 116, 70)\r";
    private const string Update = "2026-12-23 [05:20:00] Yeni sürüm 0.4.1 doğrulandı. PARDUS yeniden başlatılıyor…\r";
    private const string Open = "2026-12-23 [05:20:05] PARDUS 0.4.1 başlatıldı.\r";
    private static readonly DateTime Now = new(2026, 12, 23, 5, 20, 30);

    [Fact]
    public void A_bot_left_pinned_goes_on_after_an_update_only()
    {
        Assert.True(MainForm.LeftPinned([Stop, Update, Open, ""], Now));
        Assert.False(MainForm.LeftPinned([Stop, Open], Now)); // the user opened it
        Assert.False(MainForm.LeftPinned([Stop, Update, Open, Open], Now));
        Assert.False(MainForm.LeftPinned([Stop, Update, Open, "2026-12-23 [05:20:20] Bot başladı."], Now));
        Assert.False(MainForm.LeftPinned([Stop, "2026-12-23 [05:00:00] Bot durdu: kullanıcı durdurdu", Update, Open], Now));
        Assert.False(MainForm.LeftPinned([Stop, Update, Open], Now.AddHours(9)));
        Assert.False(MainForm.LeftPinned([], Now));
    }

    [Fact]
    public void Pinned_again_the_game_is_started_again_and_it_ends_some_time()
    {
        Assert.Equal(MainForm.PinnedStep.StartAgain, MainForm.PinnedNext(1).Step);
        Assert.Equal(MainForm.PinnedStep.RestartGame, MainForm.PinnedNext(2).Step);
        Assert.Equal(MainForm.PinnedStep.StartAgain, MainForm.PinnedNext(3).Step);
        Assert.Equal(MainForm.PinnedStep.GiveUp, MainForm.PinnedNext(7).Step);
    }
}
