using SekoBot.Bot;
using SekoBot.Capture;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

public class ItemPictureTests
{
    private static ItemPicture? Cut(string screen, int slot, int cells = 1)
    {
        using var frame = ScreenWindowTests.Screen((screen, 0, 0));
        return ItemPicture.Cut(frame, ScreenStall.Slot(frame.Width, frame.Height, slot), cells);
    }

    private static int Coloured(ItemPicture p, Func<int, int, int, bool> colour) =>
        Enumerable.Range(0, p.Width * p.Height).Count(i => p.Data[i * 4 + 3] != 0 && colour(p.Data[i * 4], p.Data[i * 4 + 1], p.Data[i * 4 + 2]));

    [Theory]
    [InlineData(3)] // boots "+0"
    [InlineData(9)] // bracelet "+4"
    [InlineData(21)] // a stack of 10
    public void The_pale_number_is_taken_out(int slot)
    {
        var picture = Cut("pazar-dukkan.png", slot);
        Assert.NotNull(picture);
        Assert.True(Coloured(picture, (b, g, r) => g > 200 && b > 200 && g - r > 25) <= 2);
    }

    [Theory]
    [InlineData(11)] // earrings "+9"
    [InlineData(12)] // bracelet "+9"
    public void The_red_number_is_taken_out(int slot)
    {
        var picture = Cut("pazar-dukkan.png", slot);
        Assert.NotNull(picture);
        Assert.True(Coloured(picture, (b, g, r) => r > 150 && g < 85 && b < 70) <= 2);
    }

    [Fact]
    public void An_empty_slot_has_no_picture() => Assert.Null(Cut("pazar-dukkan.png", 0));

    [Fact]
    public void A_sword_reaches_over_two_cells_and_a_stone_over_one()
    {
        Assert.True(Cut("pazar-dukkan.png", 5, 3)!.Height > 45);
        Assert.True(Cut("pazar-dukkan.png", 7)!.Height < 38);
    }

    [Theory]
    [InlineData(82)] // the item's box over it, its name readable
    [InlineData(83)]
    [InlineData(84)]
    [InlineData(73)] // the box's edge over its lower line
    public void What_an_items_box_covers_is_not_taken(int slot) => Assert.Null(Cut("pazar-dukkan-fiyat.png", slot));

    [Fact]
    public void A_picture_is_kept_when_seen_twice_and_a_single_pieces_goes_before_a_stacks()
    {
        string folder = Path.Combine(Path.GetTempPath(), "sekobot-resim-" + Guid.NewGuid().ToString("N"));
        try
        {
            var pictures = new ItemPictures(folder);
            var (stone, same, other) = (Cut("pazar-dukkan.png", 7)!, Cut("pazar-dukkan.png", 16)!, Cut("pazar-dukkan.png", 8)!);
            Assert.True(pictures.Wants("Kızıl Taş", stack: true, 38));
            Assert.False(pictures.Take("Kızıl Taş", true, stone));
            Assert.False(pictures.Take("Kızıl Taş", true, other));
            Assert.False(pictures.Take("Kızıl Taş", true, stone));
            Assert.True(pictures.Take("Kızıl Taş", true, same));
            Assert.False(pictures.Wants("Kızıl Taş", stack: true, 38));
            Assert.True(pictures.Wants("Kızıl Taş", stack: false, 38));
            Assert.EndsWith("~.png", ItemPictures.Find(folder, "Kızıl Taş"));
            pictures.Take("Kızıl Taş", false, stone);
            Assert.True(pictures.Take("Kızıl Taş", false, same));
            Assert.EndsWith("kiziltas.png", ItemPictures.Find(folder, "Kızıl Taş"));
            Assert.False(pictures.Wants("Kızıl Taş", stack: false, 38));
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }
    }

    /// <summary>The laptop's 1076×688 window: 27 px slots; dimmed as under an item's box when asked.</summary>
    private static ItemPicture? CutSmall(int slot, bool numbered, double light = 1)
    {
        const int w = 1076, h = 688, left = 270, top = 250;
        using var piece = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Ekran", "pazar-dukkan-kucuk.png"));
        var bytes = new byte[w * h * 4];
        for (int y = 0; y < piece.Height; y++)
            for (int x = 0; x < piece.Width; x++)
            {
                var c = piece.GetPixel(x, y);
                int i = ((y + top) * w + x + left) * 4;
                (bytes[i], bytes[i + 1], bytes[i + 2], bytes[i + 3]) = ((byte)(c.B * light), (byte)(c.G * light), (byte)(c.R * light), 255);
            }
        using var frame = Frame.FromArray(w, h, bytes);
        return ItemPicture.Cut(frame, ScreenStall.Slot(w, h, slot), 1, numbered);
    }

    [Theory]
    [InlineData(2, false)] // single pieces
    [InlineData(8, false)]
    [InlineData(47, false)]
    [InlineData(28, true)] // stacks
    [InlineData(31, true)]
    public void A_small_windows_slots_give_pictures_too(int slot, bool numbered)
    {
        Assert.NotNull(CutSmall(slot, numbered));
        Assert.Null(CutSmall(slot, numbered, light: 0.42));
    }

    [Fact]
    public void A_small_windows_empty_slot_gives_none() => Assert.Null(CutSmall(0, false));

    [Fact]
    public void A_small_windows_faint_number_is_taken_out()
    {
        static int Pale(ItemPicture p) => Coloured(p, (b, g, r) => g > 90 && b > 90 && g - r > 10);
        Assert.True(Pale(CutSmall(28, false)!) >= 6);
        Assert.True(Pale(CutSmall(28, true)!) <= 1);
    }

    [Fact]
    public void One_file_for_every_level_and_every_book()
    {
        Assert.Equal("uzunkilic", ItemPictures.FileOf("Uzun Kılıç+9"));
        Assert.Equal("becerikitabi", ItemPictures.FileOf("Beceri Kitabı: Hava kılıcı"));
    }

    [Fact]
    public void An_item_reaches_down_only_over_free_cells_of_its_grid()
    {
        Assert.Equal(3, BotEngine.FreeBelow(1, new HashSet<int> { 1 }));
        Assert.Equal(1, BotEngine.FreeBelow(1, new HashSet<int> { 1, 10 }));
        Assert.Equal(2, BotEngine.FreeBelow(28, new HashSet<int> { 28 }));
        Assert.Equal(1, BotEngine.FreeBelow(45, new HashSet<int> { 45, 54 }));
    }
}
