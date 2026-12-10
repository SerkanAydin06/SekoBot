using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>
/// The names of the mobs on screen read (for the Metin stones: "Üzüntü Metni"). The game writes a mob's name in red
/// with a dark edge right of its green "Lv.N" (<see cref="ScreenMobs"/> finds that label); its red writing is cut out
/// dark on white (the level's green and the ground left white), made 4 times bigger for Windows' text reader.
/// </summary>
internal static class ScreenMobNames
{
    private const int Scale = 4, Margin = 8, Pad = 3;

    /// <summary>A mob's name ready for the reader (taken on the looking thread, read on another).</summary>
    public static Piece Cut(Frame frame, Rectangle label)
    {
        int x0 = Math.Max(0, label.X - Pad), y0 = Math.Max(0, label.Y - Pad);
        int lw = Math.Max(1, Math.Min(frame.Width - x0, label.Width + 2 * Pad)), lh = Math.Max(1, Math.Min(frame.Height - y0, label.Height + 2 * Pad));
        int pw = lw * Scale + 2 * Margin, ph = lh * Scale + 2 * Margin;
        var data = new byte[pw * ph * 4];
        Array.Fill(data, (byte)255);
        var src = frame.Data;
        for (int y = 0; y < lh * Scale; y++)
        {
            double sy = (y + 0.5) / Scale - 0.5;
            int ya = Math.Clamp((int)Math.Floor(sy), 0, lh - 1), yb = Math.Min(lh - 1, ya + 1);
            double fy = Math.Clamp(sy - ya, 0, 1);
            for (int x = 0; x < lw * Scale; x++)
            {
                double sx = (x + 0.5) / Scale - 0.5;
                int xa = Math.Clamp((int)Math.Floor(sx), 0, lw - 1), xb = Math.Min(lw - 1, xa + 1);
                double fx = Math.Clamp(sx - xa, 0, 1);
                double Channel(int c)
                {
                    double At(int px, int py) => src[(y0 + py) * frame.Stride + (x0 + px) * 4 + c];
                    return (At(xa, ya) * (1 - fx) + At(xb, ya) * fx) * (1 - fy) + (At(xa, yb) * (1 - fx) + At(xb, yb) * fx) * fy;
                }
                double b = Channel(0), g = Channel(1), r = Channel(2);
                // How red: the writing's red well over its green and blue (the soft edge darker, still red).
                double red = r - Math.Max(g, b);
                byte v = red >= 50 && r >= 90 ? (byte)Math.Clamp(255 - (red - 50) * 3, 0, 255) : (byte)255;
                int o = ((y + Margin) * pw + x + Margin) * 4;
                data[o] = data[o + 1] = data[o + 2] = v;
            }
        }
        return new Piece(data, pw, ph);
    }

    public static async Task<string> Read(Piece piece) => (await Text.Read(piece)).Trim();

    /// <summary>A Metin stone's name, as the reader reads it ("Üzüntü Metni", "Savaş Metini", "Metn1"…).</summary>
    public static bool IsMetin(string name)
    {
        string s = name.Replace(" ", "").ToLowerInvariant();
        return s.Contains("metn") || s.Contains("metin") || s.Contains("rnetn") || s.Contains("rnetin");
    }
}
