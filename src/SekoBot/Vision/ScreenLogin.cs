using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>
/// The game's login screen from the picture (GÖRÜNTÜ mode reads no memory): on the right a dark panel with boxes one
/// under the other (name, password, server, channel), each drawn with a thin gold line round it, and under them the
/// dark "Giriş Yap" button. The boxes' gold lines are long, as wide as each other and right under each other: nothing
/// in the play looks so. (2026-12-10: the connection lost at night, the bot didn't know it was out of the game.)
/// </summary>
internal static class ScreenLogin
{
    /// <summary>The gold of the boxes' lines (seen 181,147,80 and 174,141,75).</summary>
    internal static bool Gold(byte r, byte g, byte b) =>
        r is >= 140 and <= 225 && g is >= 105 and <= 185 && b is >= 40 and <= 120 && r - b >= 60 && r - g is >= 12 and <= 60;

    /// <summary>The "Giriş Yap" button (client pixels) when the login screen shows; null when not.</summary>
    public static Rectangle? Button(Frame frame) => Find(frame, frame.Width / 2, frame.Height / 4)?.Button;

    /// <summary>The name box and the password box, each where it is written in; null when they can't be told.</summary>
    public static (Rectangle Name, Rectangle Password)? Boxes(Frame frame) =>
        AllBoxes(frame) is { } all ? (all.Name, all.Password) : null;

    /// <summary>The same with the channel's box, the lowest.</summary>
    public static (Rectangle Name, Rectangle Password, Rectangle Channel)? AllBoxes(Frame frame)
    {
        if (Find(frame, frame.Width / 2, frame.Height / 4) is not { } found || found.Lines.Length < 4)
            return null;
        var y = found.Lines;
        // The server's and the channel's box, the two lowest: the upper two stand above them by the same measure always
        // (one of those may be drawn otherwise while it is being written in).
        int server = y[^4], height = y[^3] - server, pitch = y[^2] - server;
        if (height < 8 || Math.Abs(y[^1] - y[^2] - height) > 3 || pitch < height * 1.5 || pitch > height * 3.2)
            return null;
        Rectangle At(double up) => new(found.Fields.Left, server - (int)Math.Round(pitch * up), found.Fields.Width, height);
        var (name, password) = (At(3.40), At(2.43));
        return name.Top < 0 || password.Top < name.Bottom ? null : (name, password, At(-1));
    }

    /// <summary>The name and password boxes on a picture of the game or of a whole desktop (a smaller game somewhere on it): covered before the picture leaves the computer.</summary>
    public static Rectangle? Fields(Frame frame) => Find(frame, 0, frame.Height / 8)?.Fields;

    /// <summary>A thin goldish line over most of the way, brighter than what is right above and under it.</summary>
    private static bool PaleLine(Frame frame, int y, int left, int right)
    {
        if (y < 3 || y + 3 >= frame.Height)
            return false;
        int seen = 0, all = 0;
        for (int x = left; x <= right; x += 2, all++)
        {
            var (b, g, r) = frame.Pixel(x, y);
            if (r >= 95 && r - g >= 5 && g - b >= 15 && r - b >= 35 && r - frame.Pixel(x, y - 3).R >= 20 && r - frame.Pixel(x, y + 3).R >= 20)
                seen++;
        }
        return seen >= all * 0.7;
    }

    private static (Rectangle Button, Rectangle Fields, int[] Lines)? Find(Frame frame, int x0, int least)
    {
        int w = frame.Width, h = frame.Height;
        if (w < 400 || h < 300)
            return null;
        // The boxes' lines: at least this long, from this column on.
        var lines = new List<(int Y, int Left, int Right)>();
        for (int y = h / 20; y < h * 9 / 10; y++)
        {
            int run = 0, start = 0;
            for (int x = x0; x < w; x++)
            {
                var (b, g, r) = frame.Pixel(x, y);
                if (Gold(r, g, b))
                {
                    if (run++ == 0)
                        start = x;
                    continue;
                }
                if (run >= least)
                    lines.Add((y, start, x - 1));
                run = 0;
            }
            if (run >= least)
                lines.Add((y, start, w - 1));
        }
        // The most lines with the same ends (a line a row or two thick counted once).
        (int Y, int Left, int Right)[]? best = null;
        foreach (var line in lines)
        {
            var same = lines.Where(o => Math.Abs(o.Left - line.Left) <= 4 && Math.Abs(o.Right - line.Right) <= 4).ToList();
            var apart = new List<(int Y, int Left, int Right)>();
            foreach (var o in same.OrderBy(o => o.Y))
                if (apart.Count == 0 || o.Y - apart[^1].Y > 3)
                    apart.Add(o);
            if (best == null || apart.Count > best.Length)
                best = [.. apart];
        }
        if (best is not { Length: >= 4 })
            return null;
        // The others at the same ends that aren't gold all along: cut by the mouse, or paler round the box being written in
        // (2026-12-25: the name just written, five whole lines left, the login screen not known any more, never logged in).
        for (int y = h / 20; y < h * 9 / 10; y++)
            if (best.All(l => Math.Abs(l.Y - y) > 3) && PaleLine(frame, y, best[0].Left, best[0].Right))
                best = [.. best.Append((y, best[0].Left, best[0].Right)).OrderBy(l => l.Item1)];
        // Four boxes: eight lines (six at least).
        if (best.Length < 6)
            return null;
        int left = best[0].Left, right = best[0].Right, width = right - left, bottom = best[^1].Y;
        // The button under the last box: dark from top to bottom, on both its sides (its writing in the middle).
        int[] columns = [left + width / 4, right - width / 4];
        int from = bottom + h / 40, to = Math.Min(h - 1, bottom + h / 3);
        int? top = null, end = null;
        for (int y = from; y < to; y++)
        {
            bool dark = columns.All(x => frame.Pixel(x, y) is var (b, g, r) && Math.Max(r, Math.Max(g, b)) < 30);
            if (dark)
            {
                top ??= y;
                end = y;
            }
            else if (top != null)
            {
                if (end - top >= h / 40)
                    break;
                top = end = null;
            }
        }
        if (top is not int t || end is not int e || e - t < h / 40)
            return null;
        // The upper two of the four boxes; a bit above too, the first line may be the one not seen.
        var fields = Rectangle.FromLTRB(left, Math.Max(0, best[0].Y - h / 18), right + 1, (best[0].Y + bottom) / 2);
        return (Rectangle.FromLTRB(left + width / 5, t, right - width / 5, e + 1), fields, [.. best.Select(l => l.Y)]);
    }
}
