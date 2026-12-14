using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>
/// The NPCs on screen by their names: the game writes an NPC's name in pure green over it ("Satıcı", "Demirci"; seen:
/// 0, 240, 0), with no red name beside it (mobs) nor yellow (players). The name read with Windows' text reader; the
/// NPC stands right under it.
/// </summary>
internal static class ScreenNpcs
{
    private static bool Green(byte r, byte g, byte b) => g >= 170 && r <= 50 && b <= 50;

    /// <summary>The green writings of the play's part of the screen (a name each; "Lv" of mobs too: told apart by reading).</summary>
    public static List<Rectangle> Labels(Frame frame)
    {
        int w = frame.Width, h = frame.Height;
        var found = new List<Rectangle>();
        if (w < 200 || h < 150)
            return found;
        const int cell = 3;
        int cw = w / cell, ch = h / cell;
        var on = new bool[cw, ch];
        var d = frame.Data;
        // Not the little map (top right), the bars (bottom). Over the chat too (2026-12-14 02:17: the seller's name stood
        // at ~91% of the height, just over the skill bar, not looked for; the trip went back unsold): a player's green
        // name there is read and left (only "Satıcı" is taken).
        int bottom = (int)(h * Lowest), right = (int)(w * 0.85);
        for (int cy = 0; cy < bottom / cell; cy++)
            for (int cx = 0; cx < cw; cx++)
            {
                if (cx * cell > right && cy * cell < h * 0.25)
                    continue;
                for (int y = cy * cell; y < (cy + 1) * cell && !on[cx, cy]; y++)
                    for (int x = cx * cell; x < (cx + 1) * cell; x++)
                    {
                        int i = y * frame.Stride + x * 4;
                        if (Green(d[i + 2], d[i + 1], d[i]))
                        {
                            on[cx, cy] = true;
                            break;
                        }
                    }
            }
        var seen = new bool[cw, ch];
        var stack = new Stack<(int X, int Y)>();
        for (int cy = 0; cy < ch; cy++)
            for (int cx = 0; cx < cw; cx++)
            {
                if (!on[cx, cy] || seen[cx, cy])
                    continue;
                int l = cx, r = cx, t = cy, b = cy;
                stack.Push((cx, cy));
                seen[cx, cy] = true;
                while (stack.Count > 0)
                {
                    var (x, y) = stack.Pop();
                    l = Math.Min(l, x); r = Math.Max(r, x); t = Math.Min(t, y); b = Math.Max(b, y);
                    // Letters a few pixels apart are one word: a gap of two cells across, none down.
                    for (int nx = x - 3; nx <= x + 3; nx++)
                        for (int ny = y - 1; ny <= y + 1; ny++)
                            if (nx >= 0 && ny >= 0 && nx < cw && ny < ch && on[nx, ny] && !seen[nx, ny])
                            {
                                seen[nx, ny] = true;
                                stack.Push((nx, ny));
                            }
                }
                int bw = (r - l + 1) * cell, bh = (b - t + 1) * cell;
                double s = h / 1000.0;
                if (bh >= 7 * s && bh <= 26 * s && bw >= 24 * s && bw <= 220 * s)
                    found.Add(new Rectangle(l * cell, t * cell, bw, bh));
            }
        return found;
    }

    /// <summary>A label's writing ready for the reader: its green dark on white, made 3 times bigger.</summary>
    public static Piece Cut(Frame frame, Rectangle label)
    {
        const int scale = 3, m = 8;
        int x0 = Math.Max(0, label.X - 3), y0 = Math.Max(0, label.Y - 3);
        int lw = Math.Min(frame.Width - x0, label.Width + 6), lh = Math.Min(frame.Height - y0, label.Height + 6);
        int pw = lw * scale + 2 * m, ph = lh * scale + 2 * m;
        var data = new byte[pw * ph * 4];
        Array.Fill(data, (byte)255);
        for (int y = 0; y < lh * scale; y++)
            for (int x = 0; x < lw * scale; x++)
            {
                int i = (y0 + y / scale) * frame.Stride + (x0 + x / scale) * 4, o = ((y + m) * pw + x + m) * 4;
                byte g = frame.Data[i + 1];
                bool on = frame.Data[i + 1] >= 120 && frame.Data[i + 2] <= 70 && frame.Data[i] <= 70;
                byte v = on ? (byte)Math.Max(0, 255 - g) : (byte)255;
                data[o] = data[o + 1] = data[o + 2] = v;
            }
        return new Piece(data, pw, ph);
    }

    /// <summary>How low names are looked for (of the height): over the skill bar.</summary>
    internal const double Lowest = 0.935;
    /// <summary>A name's body clicked only above this (of the height): lower is the chat (a click there opens no shop).</summary>
    internal const double ClickLowest = 0.84;

    /// <summary>
    /// Where to click to walk nearer an NPC too low on the screen to click (its body over the chat): the ground on the way
    /// to it, above the chat.
    /// </summary>
    public static Point Toward(Rectangle label, int width, int height)
    {
        double cx = width / 2.0, cy = height * 0.505, tx = label.X + label.Width / 2.0, ty = label.Bottom;
        double y = height * 0.78, t = ty - cy > 1 ? Math.Clamp((y - cy) / (ty - cy), 0, 1) : 1;
        return new((int)Math.Round(cx + (tx - cx) * t), (int)Math.Round(Math.Min(y, cy + (ty - cy) * t)));
    }

    /// <summary>Where to click an NPC whose name is there: its body, right under the name (seen: ~25 px).</summary>
    public static Point Body(Rectangle label, int height) =>
        new(label.X + label.Width / 2, label.Bottom + (int)Math.Round(25 * height / 1000.0));

    /// <summary>A name read as the market NPC's ("Satıcı"; the reader may read ı as i, l or 1).</summary>
    public static bool Seller(string read)
    {
        string t = new(read.ToLowerInvariant().Where(char.IsLetter).Select(c => c switch { 'ı' or 'i' or 'l' or 'î' => 'i', 'ş' => 's', _ => c }).ToArray());
        return t is "satici" or "saticii" || t.StartsWith("satic", StringComparison.Ordinal) && t.Length <= 8;
    }
}
