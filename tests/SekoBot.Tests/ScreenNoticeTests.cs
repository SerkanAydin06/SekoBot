using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

public class ScreenNoticeTests
{
    [Fact]
    public async Task TheWarningsOkIsFound()
    {
        if (ChatText.Engine?.RecognizerLanguage.LanguageTag.StartsWith("tr", StringComparison.OrdinalIgnoreCase) != true)
            return;
        var screen = ScreenWindowTests.Screen(("ticaret-uyarisi.png", 500, 310));
        var at = await ScreenNotice.Read(ScreenNotice.Cut(screen)!.Value);
        Assert.NotNull(at);
        Assert.InRange(at.Value.X, 750, 810);
        Assert.InRange(at.Value.Y, 645, 675);
        Assert.Null(await ScreenNotice.Read(ScreenNotice.Cut(ScreenWindowTests.Screen())!.Value));
    }

    [Fact]
    public async Task ItIsReadInASmallWindowToo()
    {
        if (ChatText.Engine?.RecognizerLanguage.LanguageTag.StartsWith("tr", StringComparison.OrdinalIgnoreCase) != true)
            return;
        // The laptop's game, 1076×688, over the market.
        var screen = ScreenWindowTests.Picture("ticaret-uyarisi-kucuk.png", 1076, 688, 340, 190);
        var at = await ScreenNotice.Read(ScreenNotice.Cut(screen)!.Value);
        Assert.NotNull(at);
        Assert.InRange(at.Value.X, 505, 570);
        Assert.InRange(at.Value.Y, 440, 465);
    }

    [Fact]
    public void OnlyThatWarningCounts()
    {
        Assert.True(ScreenNotice.IsWarning("Karşılıksız, değeri denk olmayan ticaret, pazar satışları ve eşya transferleri denetlenir"));
        Assert.False(ScreenNotice.IsWarning("Eşyayı yere atmak istiyor musun?"));
        Assert.False(ScreenNotice.IsWarning("Ticaret yapılacak oyuncu"));
        Assert.True(ScreenNotice.IsOk("Tamam"));
        Assert.True(ScreenNotice.IsOk("Tüvtam"));
        Assert.False(ScreenNotice.IsOk("Tamamla"));
        Assert.False(ScreenNotice.IsOk("Hayır"));
    }
}
