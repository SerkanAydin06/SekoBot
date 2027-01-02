using SekoBot.Config;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

public class LoginChannelTests
{
    private static bool Turkish => ChatText.Engine?.RecognizerLanguage.LanguageTag.StartsWith("tr", StringComparison.OrdinalIgnoreCase) == true;

    [Fact]
    public void A_press_on_a_screen_not_whole_is_soon_tried_again()
    {
        Assert.Equal(20, SekoBot.UI.MainForm.NextLogin(1, true, 3).TotalSeconds);
        Assert.Equal(3, SekoBot.UI.MainForm.NextLogin(3, true, 3).TotalMinutes); // never whole: as with a closed server
        Assert.Equal(3, SekoBot.UI.MainForm.NextLogin(1, false, 3).TotalMinutes);
        Assert.Equal(1, SekoBot.UI.MainForm.NextLogin(1, false, 0).TotalMinutes);
    }

    [Theory]
    [InlineData("giris-ekrani.png", 1150, 150, 3)]
    [InlineData("giris-ekrani-yazili.png", 1150, 150, 0)] // the mouse stands on its number
    [InlineData("giris-engellendi.png", 0, 0, -1)]
    [InlineData("giris-ekrani-kucuk.png", -1, 0, 3)] // the whole small game window
    public async Task The_channel_in_the_box_is_read(string file, int x, int y, int channel)
    {
        using var frame = x < 0 ? Whole(file) : ScreenWindowTests.Screen((file, x, y));
        if (ScreenLogin.AllBoxes(frame) is not { } boxes)
        {
            Assert.Equal(-1, channel);
            return;
        }
        Assert.True(ScreenLoginText.Filled(frame, boxes.Password));
        Assert.False(ScreenLoginText.Filled(frame, boxes.Name)); // blanked out in the test pictures
        if (!Turkish)
            return;
        var lines = await ScreenLoginText.Read(ScreenLoginText.Cut(frame, ScreenLoginText.Inside(boxes.Channel))!.Value);
        if (Environment.GetEnvironmentVariable("SHOT") is { } folder)
            File.AppendAllText(Path.Combine(folder, "kanal.txt"), $"{file}: {string.Join(" / ", lines)}\n");
        if (channel <= 0)
            return;
        Assert.Equal(channel, ScreenLoginText.Channel(string.Join(" ", lines.Select(l => l.Text))));
        // At no size another channel: nothing read, or the right one.
        foreach (int scale in ScreenLoginText.BoxScales)
            Assert.Contains(ScreenLoginText.Channel(string.Join(" ", (await ScreenLoginText.Read(ScreenLoginText.Cut(frame, ScreenLoginText.Inside(boxes.Channel), scale)!.Value)).Select(l => l.Text))), new[] { 0, channel });
    }

    private static SekoBot.Capture.Frame Whole(string file)
    {
        using var bmp = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Ekran", file));
        using var full = bmp.Clone(new Rectangle(0, 0, bmp.Width, bmp.Height), System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        return Of(full);
    }

    private static SekoBot.Capture.Frame Of(Bitmap bmp)
    {
        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, bmp.PixelFormat);
        var bytes = new byte[bmp.Width * bmp.Height * 4];
        System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        bmp.UnlockBits(data);
        return SekoBot.Capture.Frame.FromArray(bmp.Width, bmp.Height, bytes);
    }

    /// <summary>The game's list hasn't been seen: one drawn like its box, a name written in, both read back.</summary>
    [Fact]
    public async Task A_name_and_the_rows_of_a_list_are_read()
    {
        if (!Turkish)
            return;
        using var bmp = new Bitmap(400, 330, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        using (var font = new Font("Segoe UI", 16, FontStyle.Bold, GraphicsUnit.Pixel))
        {
            g.Clear(Color.FromArgb(8, 10, 14));
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            g.DrawString("veli2019", font, Brushes.White, 20, 6);
            for (int i = 1; i <= 6; i++)
                g.DrawString($"Kanal {i}", font, i == 2 ? Brushes.Orange : Brushes.Gainsboro, 40, 50 + i * 36);
        }
        using var frame = Of(bmp);
        string name = string.Concat((await ScreenLoginText.Read(ScreenLoginText.Cut(frame, new Rectangle(0, 0, 300, 34))!.Value)).Select(l => l.Text));
        Assert.True(ScreenLoginText.SameName(name, "veli2019", ["ali2019", "veli2019"]), name);
        var lines = await ScreenLoginText.Read(ScreenLoginText.Cut(frame, new Rectangle(0, 60, 400, 260))!.Value);
        for (int i = 1; i <= 6; i++)
        {
            var row = ScreenLoginText.Row(lines, i, Rectangle.Empty);
            Assert.True(row is { } r && r.Top + r.Height / 2 is var m && m > 50 + i * 36 && m < 50 + i * 36 + 26, $"{i}: {row} · {string.Join(" / ", lines)}");
        }
    }

    [Theory]
    [InlineData("Kanal 6", 6)]
    [InlineData("O Kana1 12", 12)]
    [InlineData("KANAL 4 (%30)", 4)]
    [InlineData("Kanal", 0)]
    [InlineData("Sunucu 3", 0)]
    [InlineData("Kanal 1140244872", 0)]
    public void Only_a_numbered_channel_counts(string text, int channel) => Assert.Equal(channel, ScreenLoginText.Channel(text));

    [Fact]
    public void A_channel_that_was_not_read_is_never_guessed()
    {
        ScreenLoginText.Line L(int n, int y) => new($"Kanal {n}", new Rectangle(50, y, 60, 14));
        var box = new Rectangle(20, 90, 300, 40);
        ScreenLoginText.Line[] lines = [L(2, 100), L(1, 140), L(2, 170), L(4, 230), new("Giriş Yap", new Rectangle(80, 300, 90, 20))];
        Assert.Null(ScreenLoginText.Row(lines, 3, box));
        Assert.Equal(170, ScreenLoginText.Row(lines, 2, box)?.Top); // the box itself isn't a row
        Assert.Null(ScreenLoginText.Row(lines, 5, box));
    }

    /// <summary>The window of the login screen: channels side by side, how full each is beside it (seen 2026-12-26).</summary>
    [Fact]
    public async Task Channels_side_by_side_are_told_apart()
    {
        Assert.Equal(["Kanal 1 %13", "Kanal 2 %16", "KANAL 3"], ScreenLoginText.Cells("Kanal 1 %13 Kanal 2 %16 KANAL 3".Split(' '), w => w).Select(c => string.Join(' ', c)));
        if (!Turkish)
            return;
        using var bmp = new Bitmap(1280, 720, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        using (var font = new Font("Segoe UI", 12, FontStyle.Bold, GraphicsUnit.Pixel))
        {
            g.Clear(Color.FromArgb(8, 10, 14));
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            for (int i = 0; i < 6; i++)
            {
                g.DrawString($"Kanal {i + 1}", font, Brushes.White, 300 + i % 3 * 240, 330 + i / 3 * 33);
                g.DrawString($"%{13 + i}", font, Brushes.White, 460 + i % 3 * 240, 330 + i / 3 * 33);
            }
        }
        using var frame = Of(bmp);
        var box = new Rectangle(1015, 400, 210, 30);
        var middle = ScreenLoginText.Middle(frame.Width, frame.Height, box);
        Assert.True(middle.Left < 300 && middle.Right > 1010 && middle.Right < 1100);
        var lines = await ScreenLoginText.Read(ScreenLoginText.Cut(frame, middle, 2)!.Value);
        for (int i = 0; i < 6; i++)
        {
            var at = ScreenLoginText.Row(lines, i + 1, box);
            Assert.True(at is { } r && Math.Abs(r.Left - (300 + i % 3 * 240)) < 12 && Math.Abs(r.Top - (333 + i / 3 * 33)) < 8, $"{i + 1}: {at} · {string.Join(" / ", lines)}");
        }
    }

    [Fact]
    public void A_name_is_the_same_only_when_no_other_account_reads_like_it()
    {
        Assert.True(ScreenLoginText.SameName("AIi01", "ali01", ["ali01", "veli"]));
        Assert.False(ScreenLoginText.SameName("ali01", "ali01", ["ali01", "aliO1"]));
        Assert.False(ScreenLoginText.SameName("ali02", "ali01", ["ali01"]));
        Assert.False(ScreenLoginText.SameName("", "ali01", ["ali01"]));
    }

    [Fact]
    public void The_last_channel_is_kept_and_gone_back_to()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        var t = new DateTime(2026, 12, 25, 22, 0, 0);
        var last = new LastChannel(folder);
        int At(double s, int channel, bool farming = true, bool other = false) => last.InGame(channel, farming, other, t.AddSeconds(s));
        At(0, 6);
        At(5, 6);
        Assert.Equal(0, last.Channel);
        At(13, 6);
        Assert.Equal(6, new LastChannel(folder).Channel);

        // Thrown out, the login screen left on 5: not noted, changed over once the farm goes on.
        last.GoBack();
        Assert.Equal(0, At(100, 5, farming: false));
        Assert.Equal(0, At(130, 5, farming: false));
        Assert.Equal(6, At(140, 5));
        Assert.Equal(0, At(142, 5));
        Assert.Equal(6, last.Channel);
        At(160, 6);
        At(175, 6);
        Assert.Equal(6, last.Channel);

        // It couldn't change over: the one it is on counts from then on.
        last.GoBack();
        At(300, 5);
        At(361, 5);
        At(375, 5);
        Assert.Equal(5, last.Channel);

        // Came in on the right one.
        last.GoBack();
        Assert.Equal(0, At(400, 5));
        Assert.Equal(0, last.Back);
        Directory.Delete(folder, true);
    }
}
