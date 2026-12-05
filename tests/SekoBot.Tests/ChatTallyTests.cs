using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The yang and items the chat tells (lines as Windows' reader gave them from the game's screen).</summary>
public class ChatTallyTests
{
    [Fact]
    public void Yang_and_items_are_counted_players_lines_not()
    {
        var chat = new ChatTally();
        // What the chat showed before: not counted.
        chat.Feed(["9 Yang Kazandın."]);
        var items = chat.Feed(
        [
            "18 Yang Kazandın.",
            "Lv.47 D3Ly: ELMAS EFSN ALTIN EFSN ALINIR PMMMM",
            "15 Yang Kazandın.",
            "XSonSuraX: 100 Yang Kazandın.",
            "Hilal Kılıç+0 Kazandın.",
            "Envanterin dolu. Eşyayı koyacak yer yok.",
            "1.250 Yang Kazandin.",
        ]);
        Assert.Equal(18 + 15 + 1250, chat.Yang);
        Assert.Equal([("Hilal Kılıç+0", 1)], items);
        Assert.Equal(1, chat.ItemCount);
    }

    [Fact]
    public void A_line_still_shown_is_not_counted_again()
    {
        var chat = new ChatTally();
        chat.Feed([]);
        chat.Feed(["Lv.37 CRUELTR: +9 dolu", "18 Yang Kazandın.", "20 Yang Kazandın."]);
        // Scrolled up one line, one new; the reader read a letter otherwise and missed a line once.
        chat.Feed(["18 Yang Kazandin.", "20 Yang Kazandın.", "18 Yang Kazandın."]);
        Assert.Equal(18 + 20 + 18, chat.Yang);
        chat.Feed(["20 Yang Kazandın.", "18 Yang Kazandın.", "Hilal Kılıç+0 Kazandın."]);
        chat.Feed(["18 Yang Kazandın.", "Hilal Kılıç+0 Kazandın.", "Hilal Kılıç+0 Kazandın."]);
        Assert.Equal(18 + 20 + 18, chat.Yang);
        Assert.Equal(2, chat.Items["Hilal Kılıç+0"]);
    }

    [Fact]
    public void Lines_with_other_numbers_are_other_lines()
    {
        var chat = new ChatTally();
        chat.Feed(["18 Yang Kazandın."]);
        chat.Feed(["19 Yang Kazandın."]);
        Assert.Equal(19, chat.Yang);
    }

    [Theory]
    [InlineData("Mavi İksir (3) Kazandın.", "Mavi İksir", 3)]
    [InlineData("Mavi İksir x2 Kazandın.", "Mavi İksir", 2)]
    [InlineData("5 adet Kırmızı İksir Kazandın.", "Kırmızı İksir", 5)]
    [InlineData("Gök Mavisi Takım+O Kazandın.", "Gök Mavisi Takım+0", 1)]
    [InlineData("Turkuaz Elbise+l Kazandın.", "Turkuaz Elbise+1", 1)]
    public void How_many_of_an_item(string line, string name, int count)
    {
        Assert.Equal((0L, name, count), ChatTally.Parse(line));
    }
}
