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
        // The market watch that ended by itself is gone on with the same way.
        const string Ended = "2026-12-23 [05:01:14] 🔁 Sürekli pazar takibi bitti (8 denemede hiçbir dükkan açılmadı; karakter dükkanların yanında mı?): 1 tur, 174 dükkan okundu.";
        Assert.True(MainForm.LeftMarket([Ended, Update, Open], Now));
        Assert.False(MainForm.LeftPinned([Ended, Update, Open], Now));
        Assert.False(MainForm.LeftMarket([Ended, Open], Now));
        Assert.False(MainForm.LeftMarket(["2026-12-23 [05:01:14] 🔁 Sürekli pazar takibi bitti (durduruldu): 1 tur", Update, Open], Now));
        Assert.False(MainForm.LeftMarket([Ended, "2026-12-23 [05:02:00] Bot başladı.", Update, Open], Now));
    }

    [Fact]
    public void A_market_watch_lost_with_its_game_is_known_after_an_update()
    {
        const string Fault = "2026-12-23 [05:01:14] Pazar taraması hatası: Ali dükkanı 45 sn içinde kapanmadı; oyunda elle kapatıp yeniden başlat.\r";
        const string Closed = "2026-12-23 [05:01:49] Seçilen pencere kapandı. Yeniden tarayın.\r";
        Assert.True(MainForm.LeftMarket([Fault, Update, Open], Now));
        Assert.True(MainForm.LeftWithTheGame([Fault, Closed, Update, Open], Now));
        Assert.False(MainForm.LeftWithTheGame([Fault, Update, Open], Now)); // the game closed later: by the user
        Assert.False(MainForm.LeftWithTheGame([Fault, Closed.Replace("05:01", "05:15"), Update, Open], Now));
        Assert.False(MainForm.LeftWithTheGame([Fault, Closed, Open], Now)); // the user opened PARDUS
        Assert.False(MainForm.LeftWithTheGame([Closed, Update, Open], Now));
        // Closed by PARDUS to open it anew; the watch ended by an error meanwhile.
        string killed = Fault[..21] + " Oyun sonlandırıldı (yeniden başlatma için).";
        Assert.True(MainForm.LeftWithTheGame([killed, Fault, Update, Open], Now));
        Assert.True(MainForm.LeftWithTheGame([killed, Fault, Update, Open, Update, Open], Now));
        Assert.False(MainForm.LeftWithTheGame([killed, Fault, Open], Now));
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
