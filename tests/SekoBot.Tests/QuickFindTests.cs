using Xunit;
using SekoBot.UI;

namespace SekoBot.Tests;

public class QuickFindTests
{
    private static QuickFind.Entry E(string title, string sub = "", string words = "", bool first = false) => new(title, sub, "cog", "Ayar", () => { }, words, first);

    private static readonly QuickFind.Entry[] All =
    [
        E("Başlat", "Seçili işi başlatır", first: true), E("HP iksiri (%)", "İksir · Beceri › İksir içme", "Can bunun altına düşünce içilir."),
        E("Satıcıdan iksir al"), E("Belli aralıkla oyundan çık", "Güvenlik · Mola › Mola"), E("Şehre girince dur"), E("Tüm günlükler", first: true),
    ];

    private static string[] Found(string query) => [.. QuickFind.Find(All, query).Select(e => e.Title)];

    [Fact]
    public void Nothing_typed_shows_the_first_ones() => Assert.Equal(["Başlat", "Tüm günlükler"], Found("  "));

    [Theory]
    [InlineData("İKSİR")]
    [InlineData("iksir")]
    [InlineData("ıksır")]
    public void Turkish_letters_and_capitals_dont_matter(string query) => Assert.Equal(["HP iksiri (%)", "Satıcıdan iksir al"], Found(query));

    [Fact]
    public void Every_word_must_be_there()
    {
        Assert.Equal(["HP iksiri (%)"], Found("hp iksir"));
        Assert.Empty(Found("iksir harita"));
    }

    [Fact]
    public void The_place_and_the_explanation_are_searched_too()
    {
        Assert.Equal(["Belli aralıkla oyundan çık"], Found("mola"));
        Assert.Equal(["HP iksiri (%)"], Found("içilir"));
    }

    [Theory]
    [InlineData("gunlkler")]  // a letter missing
    [InlineData("günlülker")] // two swapped
    [InlineData("gunnluk")]   // one too many
    public void A_single_slip_is_forgiven(string query) => Assert.Equal(["Tüm günlükler"], Found(query));

    [Fact]
    public void The_title_that_starts_with_it_comes_first() => Assert.Equal("Şehre girince dur", Found("sehre")[0]);
}

public class SettingBoardTests
{
    private static SettingCard Card(int column, int rows)
    {
        var card = new SettingCard("Grup", "cog", column);
        for (int i = 0; i < rows; i++)
            card.Add(new() { Title = "Ayar " + i, Note = "Ne yaptığı.", Controls = [new Toggle()], Width = 30, Tall = 22 });
        return card;
    }

    [Fact]
    public void Both_columns_end_on_one_line_and_nothing_overlaps()
    {
        using var page = new Panel { Size = new Size(960, 520) };
        page.Controls.AddRange([Card(0, 2), Card(0, 1), Card(1, 5), Card(2, 1)]);
        SettingBoard.Arrange(page);
        var cards = page.Controls.OfType<SettingCard>().ToList();
        Assert.False(page.AutoScroll);
        Assert.Equal(cards[1].Bottom, cards[2].Bottom);
        Assert.True(cards[3].Top > cards[2].Bottom);
        Assert.True(cards[3].Bottom <= page.Height);
        Assert.Equal(960, cards[2].Right);
        foreach (var card in cards)
            foreach (var row in card.Rows)
            {
                Assert.True(row.Bounds.Bottom <= card.Height);
                Assert.True(card.ClientRectangle.Contains(row.Controls[0].Bounds));
            }
    }

    [Fact]
    public void A_page_too_long_for_its_place_scrolls()
    {
        using var page = new Panel { Size = new Size(960, 300) };
        page.Controls.AddRange([Card(0, 14), Card(1, 2)]);
        SettingBoard.Arrange(page);
        Assert.True(page.AutoScroll);
        Assert.True(page.Controls[1].Right < 960);
    }
}
