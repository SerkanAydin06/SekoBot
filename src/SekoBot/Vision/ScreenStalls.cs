using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>
/// The market's stalls on the screen (2026-12-12, the game's cinematic mode: no names, bars or windows; seen from
/// above): bright coloured cloths and blue-grey stools on the olive grass and the grey stones. A stall already opened
/// turns see-through and pale: not found again. Found in 12 px cells (at a 1000 px high screen), neighbouring coloured
/// cells joined; the nearest to the character first.
/// </summary>
internal static class ScreenStalls
{
    private const int Cell = 12;

    /// <summary>The pixel belongs to a stall: strongly coloured and not grass (olive: green the most and dark), or bright
    /// lime (a lime cloth), or a blue-grey stool.</summary>
    internal static bool Coloured(byte b, byte g, byte r)
    {
        int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        bool grass = g >= r && g >= b && max < 150;
        bool lime = g >= r && g > b + 60 && max >= 150;
        bool stool = b > r + 15 && b > g + 10 && max > 110;
        return max - min >= 60 && !grass || lime || stool;
    }

    /// <summary>The stalls' middles, the nearest to the character (the screen's middle) first. The bottom eighth (the
    /// fountains of the market's edge, the game's buttons) left out.</summary>
    public static List<Point> Find(Frame f)
    {
        int cell = Math.Max(6, (int)Math.Round(Cell * f.Height / 1000.0));
        int cw = f.Width / cell, ch = f.Height * 7 / 8 / cell;
        var on = new bool[cw, ch];
        for (int cy = 0; cy < ch; cy++)
            for (int cx = 0; cx < cw; cx++)
            {
                int n = 0, all = 0;
                for (int y = cy * cell; y < (cy + 1) * cell; y += 2)
                    for (int x = cx * cell; x < (cx + 1) * cell; x += 2, all++)
                    {
                        int i = y * f.Stride + x * 4;
                        if (Coloured(f.Data[i], f.Data[i + 1], f.Data[i + 2]))
                            n++;
                    }
                on[cx, cy] = n * 4 > all;
            }
        var seen = new bool[cw, ch];
        var found = new List<Point>();
        var queue = new Queue<(int X, int Y)>();
        for (int y = 0; y < ch; y++)
            for (int x = 0; x < cw; x++)
            {
                if (!on[x, y] || seen[x, y])
                    continue;
                int count = 0, x0 = x, x1 = x, y0 = y, y1 = y;
                seen[x, y] = true;
                queue.Enqueue((x, y));
                while (queue.Count > 0)
                {
                    var (px, py) = queue.Dequeue();
                    count++;
                    (x0, x1, y0, y1) = (Math.Min(x0, px), Math.Max(x1, px), Math.Min(y0, py), Math.Max(y1, py));
                    foreach (var (nx, ny) in new[] { (px + 1, py), (px - 1, py), (px, py + 1), (px, py - 1) })
                        if (nx >= 0 && ny >= 0 && nx < cw && ny < ch && on[nx, ny] && !seen[nx, ny])
                        {
                            seen[nx, ny] = true;
                            queue.Enqueue((nx, ny));
                        }
                }
                // A stall is some 3–30 cells; bigger: several joined (their middle is between them), left out.
                if (count is >= 3 and <= 30)
                    found.Add(new Point((x0 + x1 + 1) * cell / 2, (y0 + y1 + 1) * cell / 2));
            }
        var me = Me(f.Width, f.Height);
        // The character itself (its clothes are coloured too).
        int mine = (int)Math.Round(0.04 * f.Height);
        found.RemoveAll(p => Math.Abs(p.X - me.X) <= mine && Math.Abs(p.Y - me.Y) <= mine);
        return [.. found.OrderBy(p => (p.X - me.X) * (p.X - me.X) + (p.Y - me.Y) * (p.Y - me.Y))];
    }

    /// <summary>Where the character stands on the screen.</summary>
    internal static Point Me(int width, int height) => new(width / 2, (int)Math.Round(height * 0.505));
}
