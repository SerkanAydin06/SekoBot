using System.Drawing.Imaging;
using SekoBot.Capture;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The game's own windows opened by the bot: the inventory (I) and the character window (C), from real pictures.</summary>
public class ScreenWindowTests
{
    private const int W = 1558, H = 1000;

    internal static Frame Screen(params (string File, int X, int Y)[] pieces)
    {
        using var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(40, 70, 30));
            foreach (var (file, x, y) in pieces)
            {
                using var piece = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Ekran", file));
                g.DrawImageUnscaled(piece, x, y);
            }
        }
        var data = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var bytes = new byte[W * H * 4];
        System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        bmp.UnlockBits(data);
        return Frame.FromArray(W, H, bytes);
    }

    /// <summary>One picture on a screen of its own size.</summary>
    internal static Frame Picture(string file, int w, int h, int x, int y)
    {
        var bytes = new byte[w * h * 4];
        using var piece = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Ekran", file));
        for (int py = 0; py < piece.Height; py++)
            for (int px = 0; px < piece.Width; px++)
            {
                var c = piece.GetPixel(px, py);
                int d = ((y + py) * w + x + px) * 4;
                (bytes[d], bytes[d + 1], bytes[d + 2], bytes[d + 3]) = (c.B, c.G, c.R, 255);
            }
        return Frame.FromArray(w, h, bytes);
    }

    [Fact]
    public void The_inventory_shows_which_slots_are_free()
    {
        using var open = Screen(("envanter-penceresi.png", 1150, 150));
        var empty = ScreenInventory.Read(open)!;
        Assert.Equal(5, ScreenInventory.Free(empty));
        Assert.True(empty[6, 5]);
        Assert.True(empty[7, 0]);
        Assert.False(empty[7, 1]);
        Assert.False(empty[0, 0]);
        using var closed = Screen(("karakter-penceresi.png", 285, 250));
        Assert.Null(ScreenInventory.Read(closed));
        // A full page, one with 3 free, and a locked page (its grey slots aren't free).
        using var full = Screen(("envanter-dolu.png", 1150, 150));
        Assert.Equal(0, ScreenInventory.Free(ScreenInventory.Read(full)!));
        using var second = Screen(("envanter-sayfa2.png", 1150, 150));
        Assert.Equal(3, ScreenInventory.Free(ScreenInventory.Read(second)!));
        using var locked = Screen(("envanter-kilitli.png", 1150, 150));
        Assert.Equal(0, ScreenInventory.Free(ScreenInventory.Read(locked)!));
        Assert.True(ScreenInventory.PageLocked(locked));
        Assert.False(ScreenInventory.PageLocked(second));
        Assert.False(ScreenInventory.PageLocked(full));
    }

    [Fact]
    public async Task A_clicked_items_menu_is_known_and_its_name_read()
    {
        using var menu = Screen(("esya-menusu.png", 905, 690), ("envanter-dolu.png", 1150, 150));
        Assert.True(ScreenItemMenu.Open(menu));
        using var none = Screen(("envanter-dolu.png", 1150, 150));
        Assert.False(ScreenItemMenu.Open(none));
        Assert.Equal(new Point(1025, 868), ScreenItemMenu.ThrowButton(W, H));
        if (ChatText.Engine?.RecognizerLanguage.LanguageTag.StartsWith("tr", StringComparison.OrdinalIgnoreCase) != true)
            return;
        Assert.Equal("Mızrak+2", (await Text.Read(ScreenItemMenu.Name(menu))).Replace(" ", ""));
    }

    [Fact]
    public void The_character_windows_numbers_are_read_by_their_shapes()
    {
        using var frame = Screen(("karakter-penceresi.png", 285, 250));
        Assert.Equal([9L, 22779L, 15237L], ScreenDigits.Read(frame, new Rectangle(345, 363, 240, 22)));
        using var later = Screen(("karakter-penceresi-10.png", 285, 250));
        Assert.Equal([10L, 1543L, 74687L], ScreenDigits.Read(later, new Rectangle(345, 363, 240, 22)));
    }

    [Fact]
    public async Task The_character_window_gives_the_name_level_and_exp()
    {
        // Only with Windows' Turkish text reader (the build machine may have another, reading otherwise).
        if (ChatText.Engine?.RecognizerLanguage.LanguageTag.StartsWith("tr", StringComparison.OrdinalIgnoreCase) != true)
            return;
        using var frame = Screen(("karakter-penceresi.png", 285, 250));
        var sheet = await ScreenCharacter.Read(ScreenCharacter.Cut(frame));
        Assert.NotNull(sheet);
        Assert.Equal("HaViTi", sheet!.Name);
        Assert.Equal(9, sheet.Level);
        Assert.Equal(22779, sheet.Exp);
        Assert.Equal(15237, sheet.Needed);
        using var later = Screen(("karakter-penceresi-10.png", 285, 250));
        var ten = await ScreenCharacter.Read(ScreenCharacter.Cut(later));
        Assert.NotNull(ten);
        Assert.Equal(10, ten!.Level);
        Assert.Equal(1543, ten.Exp);
        Assert.Equal(74687, ten.Needed);
    }

    [Theory]
    [InlineData("karakter-can-121321.png", 309)]
    [InlineData("karakter-can-120402.png", 1196)]
    [InlineData("karakter-penceresi.png", 1156)]
    public async Task The_hp_on_the_character_window_is_read(string file, int hp)
    {
        if (ChatText.Engine?.RecognizerLanguage.LanguageTag.StartsWith("tr", StringComparison.OrdinalIgnoreCase) != true)
            return;
        using var frame = Screen((file, 285, 250));
        Assert.Equal(hp, await ScreenCharacter.ReadHp(ScreenCharacter.CutHp(frame)));
    }

    [Fact]
    public void Trying_the_settings_the_bag_is_looked_at_but_nothing_thrown()
    {
        var p = new SekoBot.Config.BotProfile { VisionThrowDryRun = true, VisionKeepMinValue = 1_000_000_000 };
        var logs = new List<string>();
        var bag = new SekoBot.Bot.VisionBag(() => p, logs.Add, _ => null, pagesLocked: [true, false, true, true]);
        using var page = Screen(("envanter-sayfa2.png", 1150, 150));
        using var menu = Screen(("envanter-sayfa2.png", 1150, 150), ("esya-menusu.png", 905, 690));
        var actions = new List<SekoBot.Bot.BotAction>();
        bag.Start(TimeSpan.Zero);
        for (double t = 0; t < 400 && bag.Active; t += 0.1)
        {
            var now = TimeSpan.FromSeconds(t);
            // The menu shows a moment after an item is clicked.
            bool clicked = actions.LastOrDefault() is SekoBot.Bot.ClickAction c && c.Client.Y > 300;
            actions.AddRange(bag.Tick(clicked ? menu : page, now));
        }
        Assert.False(bag.Active);
        var clicks = actions.OfType<SekoBot.Bot.ClickAction>().Select(c => c.Client).ToList();
        // The page button and the items pointed at and clicked (their names read); never "Yere At", never Enter.
        // (The picture is the second page: its button lit; the first page locked.)
        Assert.Contains(SekoBot.Vision.ScreenInventory.Tab(W, H, 1), clicks);
        Assert.Contains(clicks, c => c.Y > 300 && c.X > 1160);
        Assert.DoesNotContain(SekoBot.Vision.ScreenItemMenu.ThrowButton(W, H), clicks);
        Assert.DoesNotContain(actions, a => a is SekoBot.Bot.KeyTapAction { Key: Keys.Enter });
        Assert.Contains(logs, l => l.Contains("Çantaya bakıldı"));
    }

    [Fact]
    public void A_million_after_a_one_and_a_comma_is_read_as_one_number()
    {
        // 2026-12-12 01:59: "1,198,015" read as 1 and 198015; the character window not read since.
        using var window = Screen(("karakter-exp-milyon.png", 0, 0));
        Assert.Equal([21L, 211085L, 1198015L], ScreenCharacter.Cut(window).Numbers);
    }

    [Fact]
    public void The_inventory_page_shown_is_known_by_its_lit_button()
    {
        using var page = Screen(("envanter-sayfa2.png", 1150, 150));
        Assert.Equal(1, ScreenInventory.ShownPage(page));
        // A look at page I with page II shown (the click on I missed): not read as page I (2026-12-11 22:58).
        Assert.True(SekoBot.Bot.BotEngine.OtherPageShown(page, 0));
        Assert.False(SekoBot.Bot.BotEngine.OtherPageShown(page, 1));
        // The 4th page looked at with the locked 3rd still shown: locked too (else the free places never added up again).
        Assert.True(SekoBot.Bot.BotEngine.LockedAfter([false, false, true, false], 3));
        Assert.False(SekoBot.Bot.BotEngine.LockedAfter([false, false, false, false], 3));
        Assert.False(SekoBot.Bot.BotEngine.LockedAfter([false, false, false, true], 3));
    }

    [Fact]
    public void A_page_is_read_only_once_its_button_is_lit_else_clicked_again()
    {
        using var page = Screen(("envanter-sayfa2.png", 1150, 150));
        var check = new SekoBot.Bot.InventoryPageCheck();
        var actions = new List<SekoBot.Bot.BotAction>();
        // The first page asked for, the second still shown: its button clicked again, a few times, then given up.
        for (int i = 0; i < SekoBot.Bot.InventoryPageCheck.MostClicks; i++)
            Assert.Equal(SekoBot.Bot.InventoryPageCheck.Result.Wait, check.Check(page, 0, actions));
        Assert.Equal(SekoBot.Bot.InventoryPageCheck.Result.Failed, check.Check(page, 0, actions));
        Assert.All(actions, a => Assert.Equal(ScreenInventory.Tab(W, H, 0), Assert.IsType<SekoBot.Bot.ClickAction>(a).Client));
        // The page shown: read once it looks the same twice.
        check.Reset();
        Assert.Equal(SekoBot.Bot.InventoryPageCheck.Result.Wait, check.Check(page, 1, actions));
        Assert.Equal(SekoBot.Bot.InventoryPageCheck.Result.Ready, check.Check(page, 1, actions));
    }

    [Theory]
    // The throw question open: the screen blurred, the bars' corner too (taken for dead before).
    [InlineData("bulanik-kose.png", true)]
    [InlineData("keskin-kose.png", false)]
    public void A_screen_blurred_by_a_window_is_known(string file, bool blurred)
    {
        Assert.Equal(blurred, ScreenBars.Blurred(Screen((file, 0, 940))));
    }
}
