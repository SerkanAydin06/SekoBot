using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

public class ScreenLoginSaysTests
{
    [Fact]
    public async Task A_closed_account_is_told_from_a_closed_server()
    {
        // The same screen: the server's upkeep, then the writing of 2026-12-25 in its place.
        using var upkeep = ScreenWindowTests.Screen(("giris-ekrani.png", 1150, 150));
        using var closed = ScreenWindowTests.Screen(("giris-ekrani.png", 1150, 150), ("giris-engellendi.png", 1228, 440));
        var (first, second) = (ScreenLoginSays.Cut(upkeep), ScreenLoginSays.Cut(closed));
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Null(ScreenLoginSays.Cut(ScreenWindowTests.Screen())); // in the game
        if (ChatText.Engine?.RecognizerLanguage.LanguageTag.StartsWith("tr", StringComparison.OrdinalIgnoreCase) != true)
            return;
        string a = await ScreenLoginSays.Read(first.Value), b = await ScreenLoginSays.Read(second.Value);
        Assert.False(ScreenLoginSays.Closed(a), a);
        Assert.True(ScreenLoginSays.Closed(b), b);
        Assert.True(ScreenNotice.Plain(a).Contains("acilmadi"), a + " | " + b);
    }

    [Theory]
    [InlineData("Bu hesap engellendi.", true)]
    [InlineData("Bu hesap engeIlendi", false)]
    [InlineData("Sunucu henüz açılmadı.", false)]
    [InlineData("Hesap bilgileri hatalı.", false)]
    [InlineData("", false)]
    public void Only_these_words_count(string text, bool closed) => Assert.Equal(closed, ScreenLoginSays.Closed(text));
}
