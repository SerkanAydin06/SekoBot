using System.Drawing;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class CenterTests
{
    [Theory]
    [InlineData(1350, 560, 4, 4)]
    [InlineData(1350, 900, 4, 2)]
    [InlineData(1000, 560, 1, 1)]
    [InlineData(320, 500, 3, 1)]
    public void The_cards_stand_so_that_the_screens_are_biggest(int width, int height, int bots, int across)
    {
        var p = BotsPage.Board.Places(new Size(width, height), bots);
        Assert.Equal(across, p.Across);
        Assert.True(p.CardW * p.Across <= width);
    }

    [Fact]
    public void Cards_that_fit_stay_inside_and_too_many_are_scrolled()
    {
        for (int bots = 1; bots <= 8; bots++)
            for (int w = 700; w <= 2400; w += 170)
                for (int h = 240; h <= 1300; h += 130)
                {
                    var p = BotsPage.Board.Places(new Size(w, h), bots);
                    int rows = (bots + p.Across - 1) / p.Across, needs = rows * (BotsPage.Board.Fixed + p.Picture + BotsPage.Board.Gap) - BotsPage.Board.Gap;
                    if (p.Fits)
                        Assert.True(needs <= h, $"{bots} bots {w}x{h}: {needs}");
                    Assert.True(p.Picture == 0 || p.Picture >= BotsPage.Board.PictureLeast);
                }
        Assert.False(BotsPage.Board.Places(new Size(700, 240), 8).Fits);
    }

    [Fact]
    public void What_can_not_be_taken_back_easily_is_asked_first()
    {
        Assert.Null(BotsPage.AskBefore("dur", "Ali", false));
        Assert.Null(BotsPage.AskBefore("basla", "Ali", false));
        Assert.Null(BotsPage.AskBefore("sat", "Ali", false));
        Assert.Null(BotsPage.AskBefore("guncelle", "Ali", false));
        Assert.Equal("Ali: oyun kapatılsın mı?", BotsPage.AskBefore("kapat", "Ali", false));
        Assert.Contains("yeniden açılsın mı", BotsPage.AskBefore("restart", "Ali", false));
        Assert.Contains("Bütün botlar durdurulsun mu", BotsPage.AskBefore("dur", "", true));
        Assert.Contains("Bütün botlar başlatılsın mı", BotsPage.AskBefore("basla", "", true));
        Assert.Contains("güncellensin mi", BotsPage.AskBefore("guncelle", "", true));
    }

    [Fact]
    public void Every_order_of_the_page_is_one_a_bot_takes()
    {
        foreach (string what in new[] { "basla", "dur", "sat", "kanal", "restart", "kapat", "guncelle" })
        {
            Assert.Contains(what, TelegramHub.Passed);
            Assert.NotEqual("Söyleniyor…", BotsPage.Doing(what));
        }
    }
}
