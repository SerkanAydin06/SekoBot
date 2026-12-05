using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>
/// The little map at the top right, read from the picture: north always up (it doesn't turn with the camera; only
/// the arrow in its middle does), the character in its middle. How far its ground slid between two looks is how far
/// the character walked, in its pixels: the bot finds its way with it without memory.
/// </summary>
internal static class ScreenMinimap
{
    /// <summary>Its middle and the radius of the ground shown (of the height; seen at 1558 × 1000: (1448, 120), 87 px).</summary>
    private const double FromRight = 0.110, Down = 0.120, Radius = 0.087;
    /// <summary>The ground compared: inside this much of the radius (the rim left out), outside the arrow.</summary>
    private const double Outer = 0.85, Inner = 0.14;

    /// <summary>The little map's ground (its light, gray; NaN where not ground: the rim, the arrow, the dots of mobs/NPCs).</summary>
    internal sealed record Disk(float[] Light, int Size, double Scale)
    {
        private Disk? _half;

        /// <summary>The same at half the size (each 2 × 2 averaged; NaN where most of them aren't ground): looked
        /// over first, quickly.</summary>
        public Disk Half()
        {
            if (_half != null)
                return _half;
            int size = Size / 2;
            var light = new float[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float sum = 0;
                    int n = 0;
                    for (int j = 0; j < 2; j++)
                        for (int i = 0; i < 2; i++)
                            if (Light[(2 * y + j) * Size + 2 * x + i] is var v && !float.IsNaN(v))
                            {
                                sum += v;
                                n++;
                            }
                    light[y * size + x] = n >= 3 ? sum / n : float.NaN;
                }
            return _half = new Disk(light, size, Scale / 2);
        }
    }

    public static (Point Middle, int Radius) Where(int w, int h) =>
        (new Point(w - (int)Math.Round(FromRight * h), (int)Math.Round(Down * h)), (int)Math.Round(Radius * h));

    public static Disk? Read(Frame frame)
    {
        int w = frame.Width, h = frame.Height;
        if (w < 400 || h < 300)
            return null;
        var (mid, r) = Where(w, h);
        int size = 2 * r + 1;
        var light = new float[size * size];
        var data = frame.Data;
        double outer = r * Outer, inner = r * Inner;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int dx = x - r, dy = y - r;
                double d = Math.Sqrt(dx * dx + dy * dy);
                int fx = mid.X + dx, fy = mid.Y + dy;
                if (d > outer || d < inner || fx < 0 || fy < 0 || fx >= w || fy >= h)
                {
                    light[y * size + x] = float.NaN;
                    continue;
                }
                int i = fy * frame.Stride + fx * 4;
                byte b = data[i], g = data[i + 1], rr = data[i + 2];
                // The dots (green mobs, yellow/white NPCs and the arrow): not the ground.
                bool dot = g > 150 && rr < 120 || rr > 200 && g > 150 && b < 120 || rr > 220 && g > 220 && b > 220;
                light[y * size + x] = dot ? float.NaN : (float)(0.299 * rr + 0.587 * g + 0.114 * b);
            }
        return new Disk(light, size, h / 1000.0);
    }

    /// <summary>
    /// How far the ground slid from <paramref name="before"/> to <paramref name="now"/> (its pixels; the character
    /// walked the other way), and how alike they were there (correlation, 1: the same).
    /// </summary>
    public static (int Dx, int Dy, double Alike) Slide(Disk before, Disk now, int most) => SlideNear(before, now, 0, 0, most);

    /// <summary>As <see cref="Slide"/>, looked for only round (<paramref name="cx"/>, <paramref name="cy"/>).</summary>
    public static (int Dx, int Dy, double Alike) SlideNear(Disk before, Disk now, int cx, int cy, int most)
    {
        int size = Math.Min(before.Size, now.Size);
        int bx = cx, by = cy;
        double best;
        if (most > 3)
        {
            // Over the half-size ground first (a quarter of the work), then finer round the best.
            Disk a = before.Half(), b = now.Half();
            int half = Math.Min(a.Size, b.Size), hx = (int)Math.Round(cx / 2.0), hy = (int)Math.Round(cy / 2.0), hm = (most + 1) / 2;
            best = double.MinValue;
            for (int sy = hy - hm; sy <= hy + hm; sy++)
                for (int sx = hx - hm; sx <= hx + hm; sx++)
                {
                    double c = Correlation(a, b, sx, sy, half, 1, 120);
                    if (c > best)
                        (best, bx, by) = (c, 2 * sx, 2 * sy);
                }
            most = 2;
        }
        best = double.MinValue;
        int ox = bx, oy = by;
        for (int sy = oy - most; sy <= oy + most; sy++)
            for (int sx = ox - most; sx <= ox + most; sx++)
            {
                double c = Correlation(before, now, sx, sy, size, 2);
                if (c > best)
                    (best, bx, by) = (c, sx, sy);
            }
        // Finest round the best.
        (ox, oy) = (bx, by);
        best = double.MinValue;
        for (int sy = oy - 1; sy <= oy + 1; sy++)
            for (int sx = ox - 1; sx <= ox + 1; sx++)
            {
                double c = Correlation(before, now, sx, sy, size, 1);
                if (c > best)
                    (best, bx, by) = (c, sx, sy);
            }
        return (bx, by, best);
    }

    /// <summary>
    /// The mobs on the little map: its green dots (seen: (57, 255, 0) at their core, 4 × 4 px), each one's middle
    /// from the map's middle (its pixels; x east, y south).
    /// </summary>
    public static List<PointF> Mobs(Frame frame)
    {
        var found = new List<PointF>();
        int w = frame.Width, h = frame.Height;
        if (w < 400 || h < 300)
            return found;
        var (mid, r) = Where(w, h);
        int size = 2 * r + 1;
        var seen = new bool[size * size];
        var data = frame.Data;
        double outer = r * 0.92;
        bool Green(int x, int y)
        {
            int fx = mid.X + x - r, fy = mid.Y + y - r;
            if (fx < 0 || fy < 0 || fx >= w || fy >= h)
                return false;
            int dx = x - r, dy = y - r;
            if (dx * dx + dy * dy > outer * outer)
                return false;
            int i = fy * frame.Stride + fx * 4;
            return data[i + 1] >= 200 && data[i + 2] <= 100 && data[i] <= 60;
        }
        var stack = new Stack<(int X, int Y)>();
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                if (seen[y * size + x] || !Green(x, y))
                    continue;
                // One dot: its green pixels joined.
                double sx = 0, sy = 0;
                int n = 0;
                seen[y * size + x] = true;
                stack.Push((x, y));
                while (stack.Count > 0)
                {
                    var (px, py) = stack.Pop();
                    sx += px; sy += py; n++;
                    foreach (var (nx, ny) in new[] { (px + 1, py), (px - 1, py), (px, py + 1), (px, py - 1) })
                        if (nx >= 0 && ny >= 0 && nx < size && ny < size && !seen[ny * size + nx] && Green(nx, ny))
                        {
                            seen[ny * size + nx] = true;
                            stack.Push((nx, ny));
                        }
                }
                if (n is >= 2 and <= 40)
                    found.Add(new PointF((float)(sx / n - r), (float)(sy / n - r)));
            }
        return found;
    }

    /// <summary>The ground of <paramref name="a"/> at (x, y) against <paramref name="b"/>'s at (x + sx, y + sy).</summary>
    internal static double Correlation(Disk a, Disk b, int sx, int sy, int size, int step, int least = 200)
    {
        double sa = 0, sb = 0, saa = 0, sbb = 0, sab = 0;
        int n = 0;
        for (int y = Math.Max(0, -sy); y < Math.Min(size, size - sy); y += step)
        {
            int rowA = y * a.Size, rowB = (y + sy) * b.Size;
            for (int x = Math.Max(0, -sx); x < Math.Min(size, size - sx); x += step)
            {
                float va = a.Light[rowA + x], vb = b.Light[rowB + x + sx];
                if (float.IsNaN(va) || float.IsNaN(vb))
                    continue;
                sa += va; sb += vb; saa += va * va; sbb += vb * vb; sab += va * vb;
                n++;
            }
        }
        if (n < least)
            return -1;
        double cov = sab - sa * sb / n, va2 = saa - sa * sa / n, vb2 = sbb - sb * sb / n;
        return va2 <= 1e-3 || vb2 <= 1e-3 ? -1 : cov / Math.Sqrt(va2 * vb2);
    }
}
