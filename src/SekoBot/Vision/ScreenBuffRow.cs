using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>
/// The row of buffs that are on, at the top left: each icon 37 px, from 14 px in and 19 px down, one each 42 px (the
/// game's windows aren't scaled). Each place's picture (gray, with a little margin round it) is read every look; a buff
/// is told by its own picture there (learned by seeing it come up after its skill was pressed: the picture in the skill
/// bar and the one in the row aren't alike enough to be matched; 2026-12-14: 0.33 for a buff that was on).
/// </summary>
internal static class ScreenBuffRow
{
    public const int Places = 10;
    private const int Left = 14, Top = 19, Pitch = 42, Size = 37;
    /// <summary>Read this far round each place (an icon a pixel or two off still found).</summary>
    internal const int Margin = 2;
    /// <summary>A place's picture is its middle, this far in (the rounded corners show the ground behind).</summary>
    private const int Inset = 4;
    internal const int Wide = Size + 2 * Margin, Inner = Size - 2 * Inset;

    /// <summary>Each place's picture (null: off the frame).</summary>
    public static float[]?[] Read(Frame frame)
    {
        var row = new float[]?[Places];
        for (int k = 0; k < Places; k++)
        {
            int x0 = Left + k * Pitch - Margin, y0 = Top - Margin;
            if (x0 < 0 || y0 < 0 || x0 + Wide > frame.Width || y0 + Wide > frame.Height)
                continue;
            var crop = new float[Wide * Wide];
            for (int y = 0; y < Wide; y++)
                for (int x = 0; x < Wide; x++)
                    crop[y * Wide + x] = Gray(frame, x0 + x, y0 + y);
            row[k] = crop;
        }
        return row;
    }

    /// <summary>A place's picture shifted by (dx, dy) (within the margin).</summary>
    public static float[] Picture(float[] crop, int dx = 0, int dy = 0)
    {
        var p = new float[Inner * Inner];
        for (int y = 0; y < Inner; y++)
            for (int x = 0; x < Inner; x++)
                p[y * Inner + x] = crop[(Margin + Inset + dy + y) * Wide + Margin + Inset + dx + x];
        return p;
    }

    /// <summary>How alike two pictures are (correlation; 1: the same, 0 for a flat one).</summary>
    public static double Like(float[] a, float[] b)
    {
        if (a.Length != b.Length)
            return 0;
        double ma = a.Average(), mb = b.Average(), ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < a.Length; i++)
        {
            double u = a[i] - ma, v = b[i] - mb;
            ab += u * v;
            aa += u * u;
            bb += v * v;
        }
        return aa < 1 || bb < 1 ? 0 : ab / Math.Sqrt(aa * bb);
    }

    /// <summary>The best likeness of a buff's picture anywhere in the row.</summary>
    public static double Best(IReadOnlyList<float[]?> row, float[] picture)
    {
        double best = 0;
        foreach (var crop in row)
        {
            if (crop == null)
                continue;
            for (int dy = -Margin; dy <= Margin; dy++)
                for (int dx = -Margin; dx <= Margin; dx++)
                    best = Math.Max(best, Like(Picture(crop, dx, dy), picture));
        }
        return best;
    }

    /// <summary>
    /// How much a place looks like an icon of the row (any icon: their frames have the same shape, the colours differ):
    /// the edges round the place against those of a buff icon seen in the game (correlation, the best shift). Seen:
    /// icons 0.31–1.0, the ground behind 0.2 at most (a single changed place on the way taken for a new icon before).
    /// </summary>
    public static double IconLike(float[] crop)
    {
        var edges = Edges(crop);
        double best = 0;
        for (int dy = -Margin; dy <= Margin; dy++)
            for (int dx = -Margin; dx <= Margin; dx++)
            {
                double s = 0, ss = 0, st = 0;
                int n = 0;
                for (int y = 0; y < Wide; y++)
                    for (int x = 0; x < Wide; x++)
                    {
                        if (!Ring[y * Wide + x])
                            continue;
                        int sx = x - dx, sy = y - dy;
                        double v = sx is >= 0 and < Wide && sy is >= 0 and < Wide ? edges[sy * Wide + sx] : 0;
                        s += v;
                        ss += v * v;
                        st += v * FrameEdges[y * Wide + x];
                        n++;
                    }
                double vv = ss - s * s / n;
                if (vv >= 1)
                    best = Math.Max(best, st / Math.Sqrt(vv * FrameNorm));
            }
        return best;
    }

    /// <summary>A place this much like an icon: an icon (see <see cref="IconLike"/>).</summary>
    internal const double IconAt = 0.25;

    private static float[] Edges(float[] crop)
    {
        var e = new float[Wide * Wide];
        for (int y = 1; y < Wide - 1; y++)
            for (int x = 1; x < Wide - 1; x++)
            {
                float gx = crop[y * Wide + x + 1] - crop[y * Wide + x - 1], gy = crop[(y + 1) * Wide + x] - crop[(y - 1) * Wide + x];
                e[y * Wide + x] = MathF.Sqrt(gx * gx + gy * gy);
            }
        return e;
    }

    /// <summary>The band round an icon's edge (its frame), at no shift.</summary>
    private static readonly bool[] Ring = MakeRing();
    private static bool[] MakeRing()
    {
        var r = new bool[Wide * Wide];
        for (int y = 2; y < Wide - 2; y++)
            for (int x = 2; x < Wide - 2; x++)
                r[y * Wide + x] = y < 7 || y >= Wide - 7 || x < 7 || x >= Wide - 7;
        return r;
    }

    /// <summary>A buff icon seen in the game (gray, with the margin round it): its edges in the band, less their mean.</summary>
    private const string Frame41 =
        "LS8uLi4wLCgvLyknKCcoKSopKiovKSguMiwrLywsKysqKicnLS8sKicsLCopLSwnJikrKSgpJyssLCopLi4rLDEwLCwuLy8wKyksKycpKygnKC" +
        "wrJyosKhxtfImRhYWOfoCDgYGBenZ1aV5haG5xdHV1cXElKiknJyYpKi4sKywoboqFSBwHAwICAwMGDREXFQ4FAwMDBgkPKU5yf2wsKiYkJiUq" +
        "MC8sLHN7ZxAeS1VgZ2RnbG9lSEVAS2NtYF9fYWNlLwRjem8lIiIlJyksMChzdWsLY2ddXltdXV1eY2p/fWphY2BmaGljdntiZwhpd3EfIiYrKi" +
        "keZ3FpCEtjTV9bWWNOZ2FdPz1NZGZzYU5hUllrZVZbTwhbcmoYLS8nJWpwagtHZFlfWWlgSHNuTDRP1MgjSH5XQWNlYWJVYldqYAxYdVIvLygo" +
        "bmIGSWlXaG5cZltOS0I8VNrErOUrljJyWmluRmNsXG9raAtQZCwrLC1jE0RzcVZmYVl1e2tzayfqk1QyrN4qZnJrYlpNbVVpX2huRQhWKy0sK1" +
        "gSY2drVk9fZjsVGiMnbVUpOUQmdS4gJCMoTU9rTWZGaHFlA2ArLS8uWg9Yal1PUmFAo9bP1dc1XSm4ggZBPdTL0d2iLX9jR2d2bGEHbCwtLixZ" +
        "FlReUllcZSPwrm59gS4V5XHoghAhT3GCpukOd1ZnenxwRAhlLCosLl0ZTmJbaVxsIdiqR46gQqzZUFftb0S8gCeg4g+Ba3dzfG44C2cqLi0xWx" +
        "pHYVRTYHMexsda5MoO7yJSIlzpCezagnjnDZZaX39xcjUMYSsuLStaHEJnXFBwYxrJmZTfBZkYaM3SGisuF+S0bN0LoUyAY3V1NgxoLCssKFwe" +
        "PlVheTcjU0FFJhKJxhXHdprAU8J5EkdRZTp2M4xtc3I4C2ImJSsnYBoyeFssIup8Ghyfz0wuWiIoCUw6G4fLcxY9hN0mKn96a0wLZyYmLStaHE" +
        "5cVTXuaowbqLFxI+AlLryZF3DJFEvxiyEWpeQhZHlpTQtlKygtLl8dQm1RtEghTeiCHWjjOEXLwuWKFK3MPDDXmUEGh9iDRXVKCmIoJjAvXhdD" +
        "bEvFuCoajO1dEevFCn3J3rwXd6I9cqClHUS2qE1OcksLYyUkMC9gG0NZUibxuUgWkNlIF8mAENGeB5W+HljRkA8VyccoY1J2OQxhKCgwL10aSF" +
        "dqQivoWlYZidVsK0BlEDCBLC6Lz3sfH5/VJW5Mb2s0DWAtLjExYRlJXGlxLjlLIWUXGF3iC7ykiNEy0GMOKjFVOx5vbUpraToLZi0uLi9SGkNW" +
        "aXw0ViPHjI/ONDdGD+bFGWZBQ8fIhMsJjVNOR2J2QAtnKigvL10ZRVlUfU1yGqy3g9HcJrxYMDFUwSDV6L1n5QaSZVdXXm9bCV8nJy0vWxpLcl" +
        "JZT2YpvaoodHROetJKaulAbIs+DLTmBqJcVF1daGkIYScmLS1aG0t4QmBsaSfApaGTllIif7rkgx0tdLDUwPEGpIZSXV1scAVfKyouLlUkOGhg" +
        "ZnFeaabSzde2MBwIpHgLHli7z8+8hRp9gFxTYmlrBlwqKisxVyw7YWBEZnh3PRsjECpllUUhNT6cTCEYGiQnWmNqV1N0amkFWykpKy1WLj1jWW" +
        "t/YWFHW0xoZhHLpg4ssNQqWWNweHFWU3ZnbYttch1TLCstLVNpRVZZbXCBUTpTiTZwkirIgqrhLExWb2liX1dkdWt0V2pJP0wrKS8vR3RKOYmS" +
        "TGJuc1Y1ZmosKCrAwT9dW0ZgZlZYandbaVZoZC9fSycoLS1Na3hHR5VBRG5wXWltaKCMKkBONkBETVdhY2NtYF1ZY1I5ZGxYJigrLClaY3A6Q3" +
        "RNX3FLaFBda3qBO2B0eGhQUFVYWldfWl5QMWJxWyAmKC4wLytbbXFCRWddT2BvYaKRjYU4b2ppZnBqaWJjXl9oSTJlfFwlKSUlMC0uLC1vbpEu" +
        "TVZfYkhdUj1RUkRKU1tgYVpUVVNNQDUvbX9cJygpKiYxLCsrLimOoph6NSYfJCIlNS80LiwkHx0cGhcZHR8veqCCRCwrKSotKTAtKSwtLBNIp5" +
        "+ptMC9x8/Ly8XBxMbAwba1xMO8uKqvVHIeKykrLyslLy4sLCkqKSwtLiwsLzIxLS8uMC8uLCgoKyooJy0vLy0pKScoKi4tKycpKy4sKywtKSsu" +
        "LSsuNTMvLCwsLSspJycoJigoKSgpKygmJSYrLiwvLg==";
    private static readonly float[] FrameEdges = MakeFrameEdges(out FrameNorm);
    private static readonly double FrameNorm;
    private static float[] MakeFrameEdges(out double norm)
    {
        var raw = Convert.FromBase64String(Frame41).Select(b => (float)b).ToArray();
        var edges = Edges(raw);
        double mean = 0;
        int n = 0;
        for (int i = 0; i < edges.Length; i++)
            if (Ring[i])
            {
                mean += edges[i];
                n++;
            }
        mean /= n;
        norm = 0;
        var t = new float[edges.Length];
        for (int i = 0; i < edges.Length; i++)
            if (Ring[i])
            {
                t[i] = (float)(edges[i] - mean);
                norm += t[i] * t[i];
            }
        return t;
    }

    /// <summary>A buff with this picture shows in the row.</summary>
    public static bool Shows(IReadOnlyList<float[]?> row, float[] picture) => Best(row, picture) >= ShowsAt;
    /// <summary>The same icon: seen 0.99+ (the row's icons are drawn the same each time); others under 0.5.</summary>
    internal const double ShowsAt = 0.85;

    private static float Gray(Frame frame, int x, int y)
    {
        int i = y * frame.Stride + x * 4;
        var d = frame.Data;
        return 0.299f * d[i + 2] + 0.587f * d[i + 1] + 0.114f * d[i];
    }
}
