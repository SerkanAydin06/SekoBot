using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>A mob seen on screen by its name: the label's box and where its body is (under the label); a Metin stone
/// when its name was read so (<see cref="ScreenMobNames"/>).</summary>
internal readonly record struct ScreenMob(Rectangle Label, Point Body, bool Metin = false);

/// <summary>
/// Finds the mobs on screen from the picture alone: over each mob the game writes a green "Lv.N" and its name in red
/// right of it (a player's name is yellow, an NPC's green without the red). One "Lv" per mob: names lying over each
/// other still count one by one. The body stands right under the label.
/// </summary>
internal static class ScreenMobs
{
    public static List<ScreenMob> Find(Frame frame, Rectangle? targetBar = null)
    {
        int w = frame.Width, h = frame.Height;
        var found = new List<ScreenMob>();
        if (w < 200 || h < 150)
            return found;
        // Cells of a few pixels: a cell is green / red when it holds such a pixel.
        int cell = Math.Max(2, h / 333);
        int cw = w / cell, ch = h / cell;
        var green = new bool[cw, ch];
        var red = new int[cw, ch];
        var data = frame.Data;
        for (int cy = 0; cy < ch; cy++)
        for (int cx = 0; cx < cw; cx++)
        {
            if (!Playfield(cx * cell, cy * cell, w, h, targetBar))
                continue;
            for (int y = cy * cell; y < (cy + 1) * cell; y++)
            {
                int row = y * frame.Stride;
                for (int x = cx * cell; x < (cx + 1) * cell; x++)
                {
                    int i = row + x * 4;
                    byte b = data[i], g = data[i + 1], r = data[i + 2];
                    if (g >= 110 && r <= 60 && b <= 60)
                        green[cx, cy] = true;
                    else if (r >= 120 && g <= 45 && b <= 45)
                        red[cx, cy]++;
                }
            }
        }
        // The "Lv" blobs: green cells joined (a cell's gap allowed), as big as that text.
        var seen = new bool[cw, ch];
        int minH = Math.Max(2, h / 200 / cell), maxH = Math.Max(4, h / 45 / cell);
        int minW = Math.Max(3, h / 110 / cell), maxW = Math.Max(6, h / 22 / cell);
        var stack = new Stack<(int X, int Y)>();
        for (int cy = 0; cy < ch; cy++)
        for (int cx = 0; cx < cw; cx++)
        {
            if (!green[cx, cy] || seen[cx, cy])
                continue;
            int l = cx, r = cx, t = cy, b = cy;
            stack.Push((cx, cy));
            seen[cx, cy] = true;
            while (stack.Count > 0)
            {
                var (x, y) = stack.Pop();
                l = Math.Min(l, x); r = Math.Max(r, x); t = Math.Min(t, y); b = Math.Max(b, y);
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx >= 0 && ny >= 0 && nx < cw && ny < ch && green[nx, ny] && !seen[nx, ny])
                    {
                        seen[nx, ny] = true;
                        stack.Push((nx, ny));
                    }
                }
            }
            int bw = r - l + 1, bh = b - t + 1;
            if (bw < minW || bw > maxW || bh < minH || bh > maxH)
                continue;
            // The name: red right of it, on its line (a gap of up to a letter or two between the words).
            int gapMost = Math.Max(3, h / 60 / cell), reach = Math.Max(10, h / 6 / cell);
            int y0 = Math.Max(0, t - 1), y1 = Math.Min(ch - 1, b + 1);
            int end = -1, redCount = 0, gap = 0;
            for (int x = r + 1; x < Math.Min(cw, r + 1 + reach); x++)
            {
                int column = 0;
                for (int y = y0; y <= y1; y++)
                    column += red[x, y];
                if (column > 0)
                {
                    end = x;
                    redCount += column;
                    gap = 0;
                }
                else if (end < 0 ? x - r > gapMost : ++gap > gapMost)
                    break;
            }
            if (end < 0 || redCount < Math.Max(8, h / 60))
                continue;
            var label = Rectangle.FromLTRB(l * cell, t * cell, (end + 1) * cell, (b + 1) * cell);
            found.Add(new ScreenMob(label, new Point(label.Left + label.Width / 2, Math.Min(h - 1, label.Bottom + h * 3 / 100))));
        }
        return found;
    }

    /// <summary>Where mobs can be: not the game's bars, buttons, minimap or the selected mob's box.</summary>
    private static bool Playfield(int x, int y, int w, int h, Rectangle? targetBar)
    {
        if (y > h * 0.93 || x > w * 0.86 && y < h * 0.36)
            return false;
        // The selected mob's box (its name and "Lv" over its red bar).
        if (targetBar is Rectangle t && x >= t.Left - t.Height && x <= t.Right + t.Height * 3 && y <= t.Bottom + t.Height && y >= t.Top - t.Height * 3)
            return false;
        return true;
    }
}
