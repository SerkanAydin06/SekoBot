using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>A player's shop in the market read from the screen (2026-12-12, Yakamoz; the owners' names wiped).</summary>
public class ScreenStallTests
{
    [Fact]
    public void A_shop_gone_from_the_screen_is_seen()
    {
        // 2026-12-24: memory had the shop open for seconds after it was gone; a second Esc opened the game's menu.
        using var shop = ScreenWindowTests.Screen(("pazar-dukkan.png", 0, 0));
        using var market = ScreenWindowTests.Screen(("pazar-tezgahlar.png", 0, 0));
        double open = ScreenStall.Dark(shop), closed = ScreenStall.Dark(market);
        Assert.True(ScreenStall.Gone(open, closed), $"{open} {closed}");
        Assert.False(ScreenStall.Gone(open, open));
        Assert.False(ScreenStall.Gone(closed, closed));
    }

    [Fact]
    public void The_shop_window_is_known_and_the_market_without_it_is_not()
    {
        using var shop = ScreenWindowTests.Screen(("pazar-dukkan.png", 0, 0));
        using var market = ScreenWindowTests.Screen(("pazar-tezgahlar.png", 0, 0));
        Assert.True(ScreenStall.Open(shop));
        Assert.False(ScreenStall.Open(market));
    }

    [Fact]
    public void The_filled_slots_are_told_from_the_empty_ones()
    {
        using var shop = ScreenWindowTests.Screen(("pazar-dukkan.png", 0, 0));
        // The left grid's first row: three empty slots, then six items; the right grid's: an item, an empty slot.
        Assert.Equal([false, false, false, true, true, true, true, true, true], Enumerable.Range(0, 9).Select(i => ScreenStall.Filled(shop, i)));
        Assert.True(ScreenStall.Filled(shop, 45));
        Assert.False(ScreenStall.Filled(shop, 46));
    }

    [Fact]
    public void The_items_box_is_found_as_what_changed_with_the_pointer_over_a_slot()
    {
        using var before = ScreenWindowTests.Screen(("pazar-dukkan.png", 0, 0));
        using var after = ScreenWindowTests.Screen(("pazar-dukkan-fiyat.png", 0, 0));
        var box = ScreenStall.Box(before, after);
        Assert.NotNull(box);
        // Seen at 750–1050 × 520–985.
        Assert.InRange(box!.Value.Left, 735, 765);
        Assert.InRange(box.Value.Right, 1035, 1090);
        Assert.InRange(box.Value.Top, 505, 535);
        Assert.InRange(box.Value.Bottom, 940, 1000);
    }

    [Fact]
    public void The_box_lines_give_the_name_the_price_and_the_bonuses()
    {
        var item = ScreenStall.Parse(["Dolunay Kılıcı+9", "Seviye: 30", "Saldırı değeri 127", "Saldırı Hızı +%15", "Ortalama Zarar %46",
            "Kritik Vuruş Şansı: +%8", "Savaşçı Sura Ninja", "Satış Fiyatı:124,999,999 Yang", "Öldürücü Darbe Taşı+4"], 124_999_999);
        Assert.NotNull(item);
        Assert.Equal("Dolunay Kılıcı+9", item!.Name);
        Assert.Equal(124_999_999, item.Price);
        Assert.Contains("Ortalama Zarar %46", item.Bonuses);
        Assert.DoesNotContain("Taşı", item.Bonuses);
        Assert.Null(ScreenStall.Parse(["Dolunay Kılıcı+9", "Seviye: 30"], null));
        // A dimmed item under the box read first ("7"): the name is the first line with a word.
        Assert.Equal("Tecrübe yüzüğü (1 sa.)", ScreenStall.Parse(["7", "Tecrübe yüzüğü (1 sa.)", "Savaşçı Sura Ninja Şaman", "satış Yang"], 3_988_888)!.Name);
        Assert.Equal((51, "Spiderx"), ScreenStall.Owner(["Lv.51 Spiderx"]));
    }
}

public class ScreenStallReadTests
{
    [Fact]
    public async Task The_items_box_is_read_to_its_name_and_price()
    {
        if (ChatText.Engine?.RecognizerLanguage.LanguageTag.StartsWith("tr", StringComparison.OrdinalIgnoreCase) != true)
            return;
        using var before = ScreenWindowTests.Screen(("pazar-dukkan.png", 0, 0));
        using var after = ScreenWindowTests.Screen(("pazar-dukkan-fiyat.png", 0, 0));
        var box = ScreenStall.Box(before, after)!.Value;
        var lines = await ScreenStall.Lines(ScreenStall.Cut(after, box));
        var item = ScreenStall.Parse(lines, ScreenPrice.Read(after, ScreenStall.PriceRow(after, box)!.Value));
        Assert.True(item != null, string.Join(" | ", lines));
        Assert.Equal("Dolunay Kılıcı+9", item!.Name);
        Assert.Equal(124_999_999, item.Price);
    }
}

public class StallBookTests
{
    [Fact]
    public void A_shop_read_again_replaces_its_older_reading_and_the_list_is_searched()
    {
        string file = Path.Combine(Path.GetTempPath(), "stall-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var book = new StallBook(file);
            book.Add(new StallRead("Ali", 51, DateTime.Now, [new StallItem(3, "Dolunay Kılıcı+9", 124_999_999, 1, "Ortalama Zarar %46")]));
            book.Add(new StallRead("Veli", 40, DateTime.Now, [new StallItem(0, "Zen Fasulye", 2_000_000, 1, ""), new StallItem(1, "Dolunay Kılıcı+7", 9_000_000, 1, "")]));
            book.Add(new StallRead("Ali", 51, DateTime.Now, [new StallItem(3, "Dolunay Kılıcı+9", 99_000_000, 1, "Ortalama Zarar %46")]));
            Assert.Equal(2, book.Shops);
            Assert.Equal(3, book.Items);
            Assert.Equal(["Dolunay Kılıcı+7", "Dolunay Kılıcı+9"], book.Find("dolunay").Select(l => l.Name));
            Assert.Equal(99_000_000, book.Find("ortalama").Single().Price);
            var again = StallBook.Load(file);
            Assert.Equal(3, again.Items);
            Assert.Contains("Zen Fasulye;2000000", File.ReadAllText(Path.ChangeExtension(file, ".csv")));
        }
        finally
        {
            File.Delete(file);
            File.Delete(Path.ChangeExtension(file, ".csv"));
        }
    }
}

public class ScreenStallCinemaTests
{
    [Fact]
    public void In_the_cinematic_mode_the_shop_is_known_and_its_items_found()
    {
        using var shop = ScreenWindowTests.Screen(("pazar-dukkan-sinematik.png", 0, 0));
        Assert.True(ScreenStall.Open(shop));
        var filled = Enumerable.Range(0, ScreenStall.Slots).Where(i => ScreenStall.Filled(shop, i)).ToList();
        // A spear and an armour two slots high (0/9, 3/12); stacks with their counts on the right.
        Assert.Equal([0, 3, 7, 9, 12, 18, 19, 26, 27, 28, 33, 34, 35, 36, 37, 39, 40, 41, 42, 43, 44, 45, 71, 80, 81, 83, 89], filled);
    }

    [Fact]
    public void A_two_slots_high_item_is_kept_once()
    {
        var spear = new ShopItemRead("Mızrak+9", 5_000_000, 1, "");
        List<StallItem> items = [new StallItem(0, "Mızrak+9", 5_000_000, 1, "")];
        Assert.True(ScreenStall.LowerHalf(items, 9, spear));
        Assert.False(ScreenStall.LowerHalf(items, 18, spear));
        Assert.False(ScreenStall.LowerHalf([new StallItem(36, "Mızrak+9", 5_000_000, 1, "")], 45, spear));
    }
}

public class ScreenStallsTests
{
    [Fact]
    public void The_stalls_round_the_character_are_found_not_the_opened_one_nor_the_character()
    {
        using var market = ScreenWindowTests.Screen(("pazar-tezgahlar-sinematik.png", 0, 0));
        var stalls = ScreenStalls.Find(market);
        Assert.InRange(stalls.Count, 150, 230);
        // The nearest: the purple-blue stall left of the character (726, 512), not the character (780, 510).
        Assert.InRange(stalls[0].X, 715, 740);
        Assert.InRange(stalls[0].Y, 500, 525);
        // The opened (pale) stall right of the character (≈ 885, 480) is not one.
        Assert.DoesNotContain(stalls, p => Math.Abs(p.X - 885) < 20 && Math.Abs(p.Y - 480) < 20);
        // Nothing in the bottom eighth (the fountains).
        Assert.All(stalls, p => Assert.True(p.Y < 875));
    }
}

public class ScreenPriceTests
{
    [Fact]
    public void The_box_prices_are_read_by_their_digits_shapes()
    {
        // Price rows of the game's item boxes (2026-12-12), 40 px apart: every digit, commas, a 1 with its wide side.
        using var rows = ScreenWindowTests.Screen(("pazar-fiyat-satirlari.png", 0, 0));
        long[] prices = [3_988_888, 299_999, 2_222_222, 1_988_888, 14_444_444, 1_710_000, 6_100_000, 549_999, 12_500_000, 455_555, 900_000, 300_000];
        Assert.Equal(prices.Select(p => (long?)p), prices.Select((_, k) => ScreenPrice.Read(rows, new Rectangle(0, k * 40, 361, 40))));
    }

    [Theory]
    [InlineData("~~~~~ ~~~~~~:3,988,888 ~~~~", 3_988_888L)]
    [InlineData("?~~~?~ 1 ,71 0,000 ?~~~~", 1_710_000L)]
    [InlineData("?~~~?~,14,444,444 ?~~~", 14_444_444L)]
    [InlineData("?~~~?~ ?2,500,000 ?~~~", null)]
    [InlineData("?~~~?~ 455,5?5 ?~~~", null)]
    public void An_unsure_digit_gives_no_price_rather_than_a_wrong_one(string shapes, long? price) =>
        Assert.Equal(price, ScreenPrice.Number(shapes));
}

public class ScreenStallBoxTests
{
    [Fact]
    public async Task The_box_is_not_taken_higher_for_what_moved_elsewhere_on_the_same_rows()
    {
        // 2026-12-12: the world moving left and right of the shop on the rows over the box: the box was taken from the
        // shop grid's top (371 against 442), the grid's items read as the item's name ("CJCJCJŞO"). Owner blanked.
        using var before = ScreenWindowTests.Screen(("pazar-kutu-once.png", 0, 0));
        using var after = ScreenWindowTests.Screen(("pazar-kutu-sonra.png", 0, 0));
        var box = ScreenStall.Box(before, after)!.Value;
        Assert.InRange(box.Top, 436, 448);
        Assert.InRange(box.Bottom, 630, 670);
        var price = ScreenPrice.Read(after, ScreenStall.PriceRow(after, box)!.Value);
        Assert.Equal(302_000L, price);
        var read = ScreenStall.Parse(await ScreenStall.Lines(ScreenStall.Cut(after, box)), price);
        // The build machine's text reader reads it "Altm", now and then nothing at all (2026-12-14): the name checked when read.
        if (read != null)
            Assert.EndsWith("Kolye+5", read.Name);
    }
}
