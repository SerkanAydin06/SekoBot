using System.Text.RegularExpressions;
using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>
/// The names of the items on the ground read (the user: "itemler yerde iken ne olduğunu anlayamıyoruz dimi"): the game
/// writes each name in white in a dark box (<see cref="ScreenItems"/> finds the box); its white writing is cut out
/// dark on white, made 4 times bigger (smoothly: the thin letters read better), for Windows' text reader.
/// </summary>
internal static class ScreenGroundNames
{
    private const int Scale = 4, Margin = 8, Pad = 3, Least = 120;

    /// <summary>A ground item's name ready for the reader (taken on the looking thread, read on another).</summary>
    public static Piece Cut(Frame frame, Rectangle label)
    {
        int x0 = Math.Max(0, label.X - Pad), y0 = Math.Max(0, label.Y);
        int lw = Math.Max(1, Math.Min(frame.Width - x0, label.Width + 2 * Pad)), lh = Math.Max(1, Math.Min(frame.Height - y0, label.Height));
        int pw = lw * Scale + 2 * Margin, ph = lh * Scale + 2 * Margin;
        var data = new byte[pw * ph * 4];
        Array.Fill(data, (byte)255);
        var src = frame.Data;
        for (int y = 0; y < lh * Scale; y++)
        {
            // Bilinear: the point between the source pixels.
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
                double most = Math.Max(r, Math.Max(g, b)), least = Math.Min(r, Math.Min(g, b));
                // The white writing (grey-white, its soft edge too) made black; the ground seen through the box left white.
                bool on = most >= Least && most - least <= 50;
                byte v = on ? (byte)Math.Clamp(255 - (most - Least + 40) * 3, 0, 255) : (byte)255;
                int o = ((y + Margin) * pw + x + Margin) * 4;
                data[o] = data[o + 1] = data[o + 2] = v;
            }
        }
        return new Piece(data, pw, ph);
    }

    /// <summary>The name as read, tidied ("Azap Yelpazesi+1", "Yang"); "" when nothing was read.</summary>
    public static async Task<string> Read(Piece piece) => Tidy(await Text.Read(piece));

    private static readonly Regex Upgrade = new(@"\s*[+•]\s*([0-9lIi|!OoCcQDûüÜ]{1,2})\s*[•.,]*$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Stray marks at the ends taken off; the upgrade at the end as the reader reads it ("+l", "•C", "+O") made digits
    /// again (the game's thin "0" is read as C or O, its "1" as l).
    /// </summary>
    internal static string Tidy(string read)
    {
        string t = Regex.Replace(read.Trim(), @"\s{2,}", " ").Trim('.', ',', '\'', '"', '`', '-', '_', '|', ':', ';', '/', ' ');
        return Upgrade.Replace(t, m => "+" + string.Concat(m.Groups[1].Value.Select(c => c switch
        {
            'l' or 'I' or 'i' or '|' or '!' => '1',
            'O' or 'o' or 'C' or 'c' or 'Q' or 'D' or 'û' or 'ü' or 'Ü' => '0',
            _ => c,
        })));
    }
}
