using System.Drawing.Imaging;
using SekoBot.Capture;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The bars read from the picture alone: pieces of a real game screen (HP 304/836, MP 212/280, the selected
/// mob 9/126) laid on a plain field where they sat.</summary>
public class ScreenBarsTests
{
    private static Frame Screen(bool target = true, int width = 1558, int height = 1000, string bottomFile = "alt-bar.png", string topFile = "hedef-bar.png")
    {
        const int W = 1558, H = 1000;
        using var full = new Bitmap(W, H, PixelFormat.Format32bppArgb);
        var bmp = full;
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(70, 95, 40)); // grass
            using var bottom = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Ekran", bottomFile));
            g.DrawImageUnscaled(bottom, 0, 940);
            if (target)
            {
                using var top = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Ekran", topFile));
                g.DrawImageUnscaled(top, 630, 0);
            }
        }
        // Another window size: the whole picture scaled (the game's interface scales with its window).
        using var sized = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(sized))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            g.DrawImage(bmp, 0, 0, width, height);
        }
        var data = sized.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var bytes = new byte[width * height * 4];
        System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        sized.UnlockBits(data);
        return Frame.FromArray(width, height, bytes);
    }

    [Fact]
    public void The_characters_hp_and_mp_and_the_selected_mobs_hp_are_read_off_the_screen()
    {
        using var frame = Screen();
        var bars = ScreenBars.Read(frame);
        Assert.InRange(bars.Hp ?? -1, 304 / 836.0 - 0.04, 304 / 836.0 + 0.04);
        Assert.InRange(bars.Mp ?? -1, 212 / 280.0 - 0.04, 212 / 280.0 + 0.04);
        Assert.InRange(bars.Target, 9 / 126.0 - 0.04, 9 / 126.0 + 0.04);
    }

    [Theory]
    [InlineData(1280, 822)]
    [InlineData(1920, 1232)]
    public void The_bars_are_found_at_other_window_sizes(int width, int height)
    {
        using var frame = Screen(width: width, height: height);
        var bars = ScreenBars.Read(frame);
        Assert.InRange(bars.Hp ?? -1, 304 / 836.0 - 0.05, 304 / 836.0 + 0.05);
        Assert.InRange(bars.Mp ?? -1, 212 / 280.0 - 0.05, 212 / 280.0 + 0.05);
        Assert.InRange(bars.Target, 9 / 126.0 - 0.05, 9 / 126.0 + 0.05);
    }

    /// <summary>Red is the HP; teal after it is what a potion is still filling, then the empty part (dark maroon).</summary>
    [Theory]
    [InlineData(0, 507)]
    [InlineData(1, 542)]
    [InlineData(2, 635)]
    [InlineData(3, 674)]
    [InlineData(4, 690)]
    [InlineData(5, 267)]
    [InlineData(6, 602 * 916 / 956)] // HP just lost (orange) and the numbers over where the red ends
    public void Hp_is_the_red_part_not_what_a_potion_is_still_filling(int shot, int hp)
    {
        using var frame = Screen(target: false, bottomFile: $"can-{shot}.png");
        var bars = ScreenBars.Read(frame);
        Assert.InRange(bars.Hp ?? -1, hp / 916.0 - 0.03, hp / 916.0 + 0.03);
        Assert.InRange(bars.Mp ?? -1, 0.97, 1);
    }

    /// <summary>The mob's bar: red, orange just lost, then dark maroon.</summary>
    [Theory]
    [InlineData("hedef-1.png", 106)]
    [InlineData("hedef-2.png", 62)]
    public void The_mobs_hp_is_the_red_part_not_what_it_just_lost(string file, int hp)
    {
        using var frame = Screen(topFile: file);
        Assert.InRange(ScreenBars.Read(frame).Target, hp / 180.0 - 0.03, hp / 180.0 + 0.03);
    }

    [Fact]
    public void Nothing_selected_reads_no_target()
    {
        using var frame = Screen(target: false);
        var bars = ScreenBars.Read(frame);
        Assert.Equal(0, bars.Target);
        Assert.NotNull(bars.Hp);
    }
}
