using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>
/// The skill slots F1–F5 on the bar at the bottom, read from the picture (the game's windows aren't scaled: in its own
/// pixels from the bottom middle). Seen: an empty slot is dark and even; a skill's picture is bright; right after it is
/// used the picture goes dark and gray and lights up again as a clock till it can be used again. A buff that is on
/// shows the same picture in the row at the top left.
/// </summary>
internal static class ScreenSkills
{
    public const int Slots = 5;
    /// <summary>Slot F1's picture: this far right of the middle, this high over the bottom; the next one each 38.8 px.</summary>
    private const int Right = 43, Up = 38, Size = 28;
    private const double Pitch = 38.8;
    /// <summary>The row of buffs that are on (top left): looked over this wide and this deep.</summary>
    private const int RowWide = 440, RowTop = 6, RowBottom = 56;

    /// <summary>One slot: whether a skill is in it, how light its picture is (its lower part: the key's name is on its
    /// top left) and its picture, gray, at half the size (to find it in the buff row).</summary>
    internal sealed record Slot(bool Filled, double Light, float[] Icon);

    public static Rectangle Box(int w, int h, int i) => new(w / 2 + Right + (int)Math.Round(i * Pitch), h - Up, Size, Size);

    public static Slot[]? Read(Frame frame)
    {
        int w = frame.Width, h = frame.Height;
        if (w < 600 || h < 400)
            return null;
        var slots = new Slot[Slots];
        for (int i = 0; i < Slots; i++)
        {
            var box = Box(w, h, i);
            double sum = 0, sum2 = 0;
            int n = 0;
            var icon = new float[Size / 2 * (Size / 2)];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    float l = Gray(frame, box.X + x, box.Y + y);
                    icon[y / 2 * (Size / 2) + x / 2] += l / 4;
                    if (y < 10)
                        continue;
                    sum += l;
                    sum2 += l * l;
                    n++;
                }
            double mean = sum / n, spread = Math.Sqrt(Math.Max(0, sum2 / n - mean * mean));
            slots[i] = new Slot(spread >= EmptySpread || mean >= EmptyLight, mean, icon);
        }
        return slots;
    }

    /// <summary>An empty slot's lower part is this even and this dark (seen: ~26 light, a few of spread).</summary>
    internal const double EmptySpread = 9, EmptyLight = 45;

    private static float Gray(Frame frame, int x, int y)
    {
        int i = y * frame.Stride + x * 4;
        var d = frame.Data;
        return 0.299f * d[i + 2] + 0.587f * d[i + 1] + 0.114f * d[i];
    }

    /// <summary>How alike the best place in the buff row is to a slot's picture (correlation; 1: the same). The row
    /// is halved four ways (each start, odd or even), so a buff at any pixel is found.</summary>
    public static double InBuffRow(Frame frame, float[] icon)
    {
        double best = 0;
        for (int py = 0; py < 2; py++)
            for (int px = 0; px < 2; px++)
                best = Math.Max(best, InRow(frame, icon, px, RowTop + py));
        return best;
    }

    private static double InRow(Frame frame, float[] icon, int left, int top)
    {
        int w = (Math.Min(frame.Width, RowWide) - left) / 2, h = (Math.Min(frame.Height, RowBottom) - top) / 2, t = Size / 2;
        if (w < t || h < t)
            return 0;
        var row = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int fx = left + 2 * x, fy = top + 2 * y;
                row[y * w + x] = (Gray(frame, fx, fy) + Gray(frame, fx + 1, fy) + Gray(frame, fx, fy + 1) + Gray(frame, fx + 1, fy + 1)) / 4;
            }
        double im = icon.Average(), ii = 0;
        foreach (var v in icon)
            ii += (v - im) * (v - im);
        if (ii < 1)
            return 0;
        double best = 0;
        for (int oy = 0; oy + t <= h; oy++)
            for (int ox = 0; ox + t <= w; ox++)
            {
                double s = 0, ss = 0, si = 0;
                for (int y = 0; y < t; y++)
                    for (int x = 0; x < t; x++)
                    {
                        double v = row[(oy + y) * w + ox + x];
                        s += v;
                        ss += v * v;
                        si += v * (icon[y * t + x] - im);
                    }
                int n = t * t;
                double vv = ss - s * s / n;
                if (vv < 1)
                    continue;
                double c = si / Math.Sqrt(vv * ii);
                if (c > best)
                    best = c;
            }
        return best;
    }
}
