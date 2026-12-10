using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>An item on the ground seen on screen by its name: the name's box (clicked to pick it up).</summary>
/// <param name="Owned">Someone's name stands over it in green: it is still someone's (ours, or another player's, who
/// killed the mob); a while later the game takes the name off and anyone may pick it up.</param>
/// <param name="Name">Its name as read off the ground (null: not read).</param>
/// <param name="Important">One not to miss (see <see cref="Bot.VisionItems.Important"/>): gone for even in a fight.</param>
/// <param name="Skip">Read as one that would be thrown once picked up: left lying.</param>
/// <param name="Reading">New, its name being read: not gone for for a moment (it may be one left lying).</param>
/// <param name="Event">One of the game's event items (taken even while a Metin stone is broken).</param>
internal readonly record struct ScreenItem(Rectangle Label, bool Owned = false, string? Name = null, bool Important = false,
    bool Skip = false, bool Reading = false, bool Event = false)
{
    public Point Spot => new(Label.Left + Label.Width / 2, Label.Top + Label.Height / 2);
}

/// <summary>
/// Finds the items on the ground from the picture alone: the game writes each one's name in white in a dark,
/// see-through box ("Yang", "Gök Mavisi Elbise+0"; an item still someone's has the owner's name over it in green).
/// White writing with the ground darker right round it than further off is such a box (the white labels of the
/// game's own buttons have no box).
/// </summary>
internal static class ScreenItems
{
    public static List<ScreenItem> Find(Frame frame, Rectangle? targetBar = null)
    {
        int w = frame.Width, h = frame.Height;
        var found = new List<ScreenItem>();
        if (w < 200 || h < 150)
            return found;
        int cell = Math.Max(2, h / 333);
        int cw = w / cell, ch = h / cell;
        var white = new int[cw, ch];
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
                    if (r >= 185 && g >= 185 && b >= 185 && Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) <= 35)
                        white[cx, cy]++;
                }
            }
        }
        // Lines of writing: white cells joined (a space between words allowed).
        var seen = new bool[cw, ch];
        int gap = Math.Max(2, h / 90 / cell);
        int minH = Math.Max(2, h / 140 / cell), maxH = Math.Max(4, h / 40 / cell), minW = Math.Max(4, h / 70 / cell);
        var stack = new Stack<(int X, int Y)>();
        for (int cy = 0; cy < ch; cy++)
        for (int cx = 0; cx < cw; cx++)
        {
            if (white[cx, cy] == 0 || seen[cx, cy])
                continue;
            int l = cx, r = cx, t = cy, b = cy, pixels = 0;
            stack.Push((cx, cy));
            seen[cx, cy] = true;
            while (stack.Count > 0)
            {
                var (x, y) = stack.Pop();
                pixels += white[x, y];
                l = Math.Min(l, x); r = Math.Max(r, x); t = Math.Min(t, y); b = Math.Max(b, y);
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -gap; dx <= gap; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx >= 0 && ny >= 0 && nx < cw && ny < ch && white[nx, ny] > 0 && !seen[nx, ny])
                    {
                        seen[nx, ny] = true;
                        stack.Push((nx, ny));
                    }
                }
            }
            int bw = r - l + 1, bh = b - t + 1;
            if (bh < minH || bh > maxH || bw < minW || bw < bh * 2 || pixels < Math.Max(12, h / 50))
                continue;
            var text = Rectangle.FromLTRB(l * cell, t * cell, (r + 1) * cell, (b + 1) * cell);
            if (InDarkBox(frame, text))
                found.Add(new ScreenItem(Rectangle.Inflate(text, cell * 2, cell)));
        }
        // The words of one name found apart (a wide space): one item.
        for (int i = 0; i < found.Count; i++)
        for (int j = found.Count - 1; j > i; j--)
        {
            var a = found[i].Label;
            var c = found[j].Label;
            bool sameLine = Math.Abs(a.Top - c.Top) <= cell * 2 && Math.Abs(a.Bottom - c.Bottom) <= cell * 2;
            if (sameLine && Math.Max(a.Left, c.Left) - Math.Min(a.Right, c.Right) <= gap * cell * 2)
            {
                found[i] = new ScreenItem(Rectangle.Union(a, c));
                found.RemoveAt(j);
                j = found.Count;
            }
        }
        var labels = found.Select(i => i.Label).ToList();
        for (int i = 0; i < found.Count; i++)
            if (OwnerOver(frame, found[i].Label, labels))
                found[i] = found[i] with { Owned = true };
        return found;
    }

    /// <summary>
    /// The owner's name over the item's name in the same box: bright green writing (the game's pure green) right
    /// above it, within the name's width (both are written in the middle of the box; a mob's green "Lv" beside the
    /// box is no owner). Only below another item's name lying just over it: names lying over each other, the green
    /// over the upper one is its owner, not the lower one's.
    /// </summary>
    private static bool OwnerOver(Frame frame, Rectangle label, List<Rectangle> others)
    {
        int h = frame.Height;
        int x0 = Math.Max(0, label.Left), x1 = Math.Min(frame.Width, label.Right);
        int y0 = Math.Max(0, label.Top - h * 22 / 1000), y1 = Math.Min(h, label.Top + 1);
        foreach (var o in others)
            if (o != label && o.Top < label.Top && o.Bottom > y0 && o.Left < x1 && o.Right > x0)
                y0 = Math.Max(y0, o.Bottom);
        int green = 0, gl = int.MaxValue, gr = -1, gt = int.MaxValue, gb = -1;
        var data = frame.Data;
        for (int y = y0; y < y1; y++)
        for (int x = x0; x < x1; x++)
        {
            int i = y * frame.Stride + x * 4;
            if (data[i + 1] >= 150 && data[i + 2] <= 60 && data[i] <= 60)
            {
                green++;
                gl = Math.Min(gl, x); gr = Math.Max(gr, x); gt = Math.Min(gt, y); gb = Math.Max(gb, y);
            }
        }
        if (green < Math.Max(10, h / 50))
            return false;
        // A mob's green "Lv.3" has its red name right after it; an owner's name has the dark box round it.
        int red = 0;
        for (int y = gt; y <= gb; y++)
        for (int x = gr + 1; x < Math.Min(frame.Width, gr + 1 + h * 2 / 100); x++)
        {
            int i = y * frame.Stride + x * 4;
            if (data[i + 2] >= 120 && data[i + 1] <= 45 && data[i] <= 45)
                red++;
        }
        return red < 5;
    }

    /// <summary>
    /// The writing sits in the game's dark box: the ground just above and below it (inside the box) darker than a
    /// little further off (outside it).
    /// </summary>
    private static bool InDarkBox(Frame frame, Rectangle text)
    {
        int pad = Math.Max(2, frame.Height / 250);
        int x0 = Math.Max(0, text.Left), x1 = Math.Min(frame.Width, text.Right);
        double inside = (Light(frame, x0, x1, text.Top - pad, text.Top - 1) + Light(frame, x0, x1, text.Bottom, text.Bottom + pad - 1)) / 2;
        double outside = Math.Max(Light(frame, x0, x1, text.Top - pad * 6, text.Top - pad * 4),
                                  Light(frame, x0, x1, text.Bottom + pad * 4, text.Bottom + pad * 6));
        // Darker than round it, or just very dark (names lying over each other: their boxes round each other).
        return inside < 70 && (inside < outside * 0.8 + 5 || inside < 45);
    }

    /// <summary>The mean lightness (0..255) of rows <paramref name="y0"/>..<paramref name="y1"/>; 255 off the picture.</summary>
    private static double Light(Frame frame, int x0, int x1, int y0, int y1)
    {
        y0 = Math.Max(0, y0);
        y1 = Math.Min(frame.Height - 1, y1);
        if (y1 < y0 || x1 <= x0)
            return 255;
        long sum = 0;
        int n = 0;
        var data = frame.Data;
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x < x1; x++)
        {
            int i = y * frame.Stride + x * 4;
            sum += (data[i] + data[i + 1] + data[i + 2]) / 3;
            n++;
        }
        return (double)sum / n;
    }

    /// <summary>Where items can be: not the game's bars, buttons (with their white names), minimap, chat line or the
    /// selected mob's box.</summary>
    private static bool Playfield(int x, int y, int w, int h, Rectangle? targetBar)
    {
        // The buttons down the left (Görevler … Statü / Becerileri Geliştir), in the top left corner, and the chat
        // over the skill bar (white names on a dark box, like an item's).
        if (y > h * 0.91 || x > w * 0.86 && y < h * 0.36 || x < w * 0.12 && y > h * 0.18 && y < h * 0.86 || x < w * 0.1 && y < h * 0.12
            || x > w * 0.22 && x < w * 0.76 && y > h * 0.85)
            return false;
        if (targetBar is Rectangle t && x >= t.Left - t.Height && x <= t.Right + t.Height * 3 && y <= t.Bottom + t.Height && y >= t.Top - t.Height * 3)
            return false;
        return true;
    }
}
