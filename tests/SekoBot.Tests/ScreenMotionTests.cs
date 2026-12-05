using SekoBot.Capture;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>Walking seen on screen: the ground sliding under the character from one look to the next.</summary>
public class ScreenMotionTests
{
    /// <summary>A ground of patches (like grass and paths), seen from <paramref name="x"/>, <paramref name="y"/>.</summary>
    private static Frame Ground(int x, int y, int moverAt = -1)
    {
        const int W = 1558, H = 1000;
        var bytes = new byte[W * H * 4];
        for (int py = 0; py < H; py++)
        for (int px = 0; px < W; px++)
        {
            int gx = px + x, gy = py + y;
            uint n = (uint)((gx / 9) * 73856093 ^ (gy / 9) * 19349663);
            n = (n ^ (n >> 13)) * 1274126177;
            byte v = (byte)(40 + (n >> 24) % 90);
            int i = (py * W + px) * 4;
            bytes[i] = (byte)(v / 2);
            bytes[i + 1] = v;
            bytes[i + 2] = (byte)(v * 2 / 3);
            bytes[i + 3] = 255;
        }
        // A mob walking by (moves on its own; the ground doesn't).
        if (moverAt >= 0)
            for (int py = 300; py < 340; py++)
            for (int px = moverAt; px < moverAt + 40; px++)
            {
                int i = (py * W + px) * 4;
                bytes[i] = bytes[i + 1] = bytes[i + 2] = 20;
            }
        return Frame.FromArray(W, H, bytes);
    }

    [Fact]
    public void Standing_the_ground_stays_though_mobs_walk_by()
    {
        using var a = Ground(0, 0, moverAt: 400);
        using var b = Ground(0, 0, moverAt: 470);
        Assert.Equal(0, ScreenMotion.Slide(ScreenMotion.Thumb(a)!, ScreenMotion.Thumb(b)!));
    }

    [Theory]
    [InlineData(40, 0)]
    [InlineData(-60, 40)]
    [InlineData(100, -80)]
    public void Walking_the_ground_slides_about_as_far(int dx, int dy)
    {
        using var a = Ground(0, 0);
        using var b = Ground(dx, dy);
        double slide = Assert.IsType<double>(ScreenMotion.Slide(ScreenMotion.Thumb(a)!, ScreenMotion.Thumb(b)!));
        Assert.InRange(slide, Math.Sqrt(dx * dx + dy * dy) * 0.8, Math.Sqrt(dx * dx + dy * dy) * 1.3);
    }

    [Fact]
    public void A_wholly_new_picture_gives_no_answer()
    {
        using var a = Ground(0, 0);
        using var b = Ground(5000, 7000);
        Assert.Null(ScreenMotion.Slide(ScreenMotion.Thumb(a)!, ScreenMotion.Thumb(b)!));
    }
}
