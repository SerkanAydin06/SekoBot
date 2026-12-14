using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>Selling by the picture: the shop window, the game's questions (selling, throwing) read.</summary>
public class ScreenShopTests
{
    [Fact]
    public void The_shop_window_is_known_by_its_title()
    {
        Assert.True(ScreenShop.Open(ScreenWindowTests.Screen(("satici-dukkan.png", 390, 110))));
        Assert.False(ScreenShop.Open(ScreenWindowTests.Screen(("satis-sorusu.png", 430, 330))));
        Assert.False(ScreenShop.Open(ScreenWindowTests.Screen(("envanter-penceresi.png", 0, 0))));
        foreach (var other in new[] { "buyuk-harita-2.png", "buyuk-harita-3.png", "buyuk-harita-4.png", "satici-kasaba.png" })
            Assert.True(ScreenShop.Likeness(ScreenWindowTests.Screen((other, 0, 0))) < ScreenShop.Alike, other);
    }

    [Fact]
    public void The_shop_window_a_pixel_off_is_known_and_its_close_button_found()
    {
        // Seen live: the shop open (the inventory beside it) a pixel up and left: not known, the seller clicked again
        // and the windows left open.
        var frame = ScreenWindowTests.Screen(("satici-dukkan-2.png", 0, 0));
        Assert.True(ScreenShop.Open(frame), $"{ScreenShop.Likeness(frame):0.000}");
        var close = ScreenShop.Close(frame);
        Assert.InRange(close.X, 695, 705);
        Assert.InRange(close.Y, 131, 141);
    }

    [Theory]
    [InlineData("Orkide Kılıcı+0 (1 adet) eşyasını 1,600 Yang karşılığında satmak ister misin?", "Orkide Kılıcı+0", 1, 1600)]
    [InlineData("Bakır Küpe+0 (3 adet) eşyasını 120 Yang karşılığında satmak ister misin?", "Bakır Küpe+0", 3, 120)]
    public void A_selling_question_gives_the_item_and_its_price(string text, string name, int count, long price)
    {
        Assert.Equal((name, count, price), ScreenQuestion.Selling(text));
    }

    [Fact]
    public async Task The_selling_question_is_read_with_its_buttons()
    {
        if (!ChatText.Available || ChatText.Engine?.RecognizerLanguage.LanguageTag.StartsWith("tr") != true)
            return;
        var read = await ScreenQuestion.Read(ScreenQuestion.Cut(ScreenWindowTests.Screen(("satis-sorusu.png", 430, 330))));
        Assert.NotNull(read);
        var sell = ScreenQuestion.Selling(read!.Text);
        Assert.NotNull(sell);
        Assert.Equal(1600, sell!.Value.Price);
        Assert.Contains("Orkide", sell.Value.Name);
        Assert.InRange(read.Yes!.Value.X, 650, 705);
        Assert.InRange(read.Yes.Value.Y, 535, 570);
        Assert.InRange(read.No!.Value.X, 855, 910);
        var thrown = await ScreenQuestion.Read(ScreenQuestion.Cut(ScreenWindowTests.Screen(("yere-at-sorusu.png", 430, 330))));
        Assert.Contains("düşürmek", thrown!.Text);
        Assert.InRange(thrown.Yes!.Value.Y, 555, 585);
    }

    [Fact]
    public void The_seller_at_the_bottom_over_the_chat_is_found_and_walked_to_first()
    {
        // 2026-12-14 02:17: "Satıcı" at ~(860, 910), over the skill bar; names weren't looked for below 84%, the trip
        // went back unsold. Its body there is the chat: the ground on the way to it is clicked, above the chat.
        var frame = ScreenWindowTests.Screen(("satici-altta.png", 0, 0));
        var labels = ScreenNpcs.Labels(frame);
        var seller = Assert.Single(labels, l => l.Contains(860, 910));
        Assert.True(ScreenNpcs.Body(seller, frame.Height).Y > frame.Height * ScreenNpcs.ClickLowest);
        var go = ScreenNpcs.Toward(seller, frame.Width, frame.Height);
        Assert.True(go.Y <= frame.Height * 0.78 + 1 && go.Y > frame.Height * 0.6);
        Assert.InRange(go.X, 779, 860);
    }

    [Fact]
    public async Task The_seller_is_found_by_its_green_name()
    {
        var frame = ScreenWindowTests.Screen(("satici-kasaba.png", 600, 340));
        var labels = ScreenNpcs.Labels(frame);
        // "Satıcı" (at ~754, 430) and "Biyolog Chaegirab" (~1100, 366).
        Assert.Contains(labels, l => l.Contains(754, 430));
        Assert.Contains(labels, l => l.Contains(1100, 366));
        if (!ChatText.Available || ChatText.Engine?.RecognizerLanguage.LanguageTag.StartsWith("tr") != true)
            return;
        var names = new List<(string, Rectangle)>();
        foreach (var l in labels)
            names.Add((await Text.Read(ScreenNpcs.Cut(frame, l)), l));
        var seller = Assert.Single(names, n => ScreenNpcs.Seller(n.Item1));
        Assert.True(seller.Item2.Contains(754, 430), string.Join(" / ", names.Select(n => n.Item1)));
        var body = ScreenNpcs.Body(seller.Item2, 1000);
        Assert.InRange(body.Y, 445, 470);
    }

    [Fact]
    public void The_games_esc_menu_is_known_and_no_other_screen_is_taken_for_it()
    {
        Assert.True(ScreenGameMenu.Open(ScreenWindowTests.Screen(("esc-menusu.png", 0, 0))));
        foreach (var other in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Ekran"), "*.png"))
        {
            string name = Path.GetFileName(other);
            if (name == "esc-menusu.png")
                continue;
            Assert.False(ScreenGameMenu.Open(ScreenWindowTests.Screen((name, 0, 0))), name);
        }
    }
}
