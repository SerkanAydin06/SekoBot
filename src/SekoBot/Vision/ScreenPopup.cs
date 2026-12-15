using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>
/// A window the game opens over the play by itself (seen: an ad, "Güneş Özütü — Satın al", after a level up), known
/// by its close button: a dark red square with a light X at its top right corner. Looked for in the upper middle of
/// the screen, right of the middle, where such a window's corner lies. Only that button is ever clicked.
/// </summary>
internal static class ScreenPopup
{
    /// <summary>The close button's light at half size (of a 1000 px high screen: the button 30 × 28 px), as seen.</summary>
    private const int TW = 15, TH = 14;
    private static readonly double[] Template =
    [
        51, 22, 16, 17, 18, 20, 22, 22, 21, 19, 17, 17, 15, 28, 45,
        24, 28, 48, 53, 59, 64, 68, 68, 66, 61, 54, 51, 36, 19, 52,
        22, 35, 31, 32, 43, 39, 39, 42, 37, 39, 36, 28, 33, 20, 38,
        23, 33, 33, 59, 115, 71, 41, 39, 45, 102, 89, 32, 30, 20, 25,
        26, 39, 34, 49, 114, 130, 70, 47, 102, 113, 53, 29, 35, 22, 27,
        24, 41, 35, 28, 50, 116, 127, 111, 123, 61, 28, 30, 36, 23, 30,
        25, 42, 38, 33, 32, 56, 122, 123, 87, 31, 33, 29, 36, 23, 28,
        26, 42, 35, 33, 42, 102, 113, 101, 118, 62, 33, 28, 36, 23, 26,
        24, 41, 34, 38, 90, 115, 61, 41, 93, 110, 53, 26, 33, 22, 25,
        22, 38, 32, 62, 112, 63, 28, 28, 36, 78, 59, 22, 30, 21, 27,
        24, 36, 27, 28, 45, 27, 30, 28, 23, 27, 19, 22, 29, 21, 29,
        36, 20, 15, 18, 19, 23, 25, 22, 21, 18, 18, 18, 15, 29, 70,
        55, 34, 12, 13, 17, 19, 21, 20, 18, 16, 15, 15, 23, 61, 52,
        36, 65, 26, 26, 28, 29, 29, 29, 28, 28, 27, 25, 45, 62, 23,
    ];

    /// <summary>How alike (correlation) the button must be.</summary>
    internal const double Least = 0.8;

    private static readonly double[] Centered = Center(Template, out TemplateNorm);
    private static readonly double TemplateNorm;

    /// <summary>The big event window's close button (2026-12-15 03:22, "Yakamoz Sandığı" after logging in again: a dark
    /// blue square with a gold X, 70 px at a 1000 px high screen; not known, the bot died under it 606 times in 4 hours),
    /// its light in cells of <see cref="GoldCell"/> px.</summary>
    private static readonly double[] Gold = [27,100,57,57,58,55,57,58,56,56,54,57,52,101,99,67,23,31,27,26,26,26,26,27,28,28,28,34,22,95,63,22,21,26,28,28,28,28,29,28,27,27,26,33,50,34,23,21,25,29,37,28,27,27,28,34,27,26,24,53,28,23,19,22,96,144,44,26,25,113,136,26,24,22,49,27,21,18,20,41,153,146,31,91,157,70,22,21,18,48,27,19,16,20,24,48,146,148,162,89,22,21,18,15,38,25,18,14,17,21,24,101,164,156,26,21,19,16,14,35,24,17,13,15,16,55,125,123,147,99,17,15,13,13,34,21,16,12,14,41,71,72,14,56,85,72,13,12,12,32,19,14,12,14,63,79,16,15,12,51,72,11,11,11,30,18,13,11,12,12,15,13,12,10,9,13,10,10,11,23,18,9,8,10,11,11,10,9,9,9,9,9,9,13,26,16,8,9,11,12,11,11,11,11,11,11,11,11,9,39];
    private const double GoldCell = 4.6;
    /// <summary>How alike the gold button must be.</summary>
    internal const double GoldLeast = 0.8;
    private static readonly double[] GoldCentered = Center(Gold, out GoldNorm);
    private static readonly double GoldNorm;

    private static double[] Center(double[] t, out double norm)
    {
        double mean = t.Average();
        var c = t.Select(v => v - mean).ToArray();
        norm = Math.Sqrt(c.Sum(v => v * v));
        return c;
    }

    /// <summary>Where the close button of a window over the play is (null: none), and how alike it was.</summary>
    public static (Point Close, double Score)? Find(Frame frame)
    {
        var (close, score) = Best(frame);
        if (score >= Least)
            return (close, score);
        var (gold, goldScore) = BestGold(frame);
        return goldScore >= GoldLeast ? (gold, goldScore) : null;
    }

    internal static (Point Close, double Score) Best(Frame frame) =>
        Best(frame, Centered, TemplateNorm, 2.0, 0.45, 0.03);

    /// <summary>The big event window's gold X (its corner further right and higher than the ads').</summary>
    internal static (Point Close, double Score) BestGold(Frame frame) =>
        Best(frame, GoldCentered, GoldNorm, GoldCell, 0.6, 0);

    private static (Point Close, double Score) Best(Frame frame, double[] centered, double templateNorm, double cell,
        double right, double top)
    {
        int w = frame.Width, h = frame.Height;
        if (w < 200 || h < 150)
            return (default, 0);
        double f = cell * h / 1000; // one template cell, in screen pixels
        int x0 = w / 2, x1 = Math.Min(w, w / 2 + (int)(right * h)), y0 = (int)(top * h), y1 = (int)(0.45 * h);
        int cw = (int)((x1 - x0) / f), ch = (int)((y1 - y0) / f);
        if (cw < TW || ch < TH)
            return (default, 0);
        // The region's light in cells of f × f.
        var cells = new double[cw * ch];
        var data = frame.Data;
        for (int j = 0; j < ch; j++)
        {
            int ya = y0 + (int)(j * f), yb = Math.Max(ya + 1, y0 + (int)((j + 1) * f));
            for (int i = 0; i < cw; i++)
            {
                int xa = x0 + (int)(i * f), xb = Math.Max(xa + 1, x0 + (int)((i + 1) * f));
                double sum = 0;
                int n = 0;
                for (int y = ya; y < yb; y++)
                {
                    int row = y * frame.Stride;
                    for (int x = xa; x < xb; x++)
                    {
                        int k = row + x * 4;
                        sum += 0.114 * data[k] + 0.587 * data[k + 1] + 0.299 * data[k + 2];
                        n++;
                    }
                }
                cells[j * cw + i] = sum / n;
            }
        }
        double best = -1;
        int bi = 0, bj = 0;
        int count = TW * TH;
        for (int j = 0; j + TH <= ch; j++)
            for (int i = 0; i + TW <= cw; i++)
            {
                double sum = 0, sq = 0, cross = 0;
                for (int ty = 0; ty < TH; ty++)
                {
                    int row = (j + ty) * cw + i, trow = ty * TW;
                    for (int tx = 0; tx < TW; tx++)
                    {
                        double v = cells[row + tx];
                        sum += v;
                        sq += v * v;
                        cross += v * centered[trow + tx];
                    }
                }
                double var = sq - sum * sum / count;
                if (var <= 1e-6)
                    continue;
                double score = cross / (Math.Sqrt(var) * templateNorm);
                if (score > best)
                    (best, bi, bj) = (score, i, j);
            }
        return (new Point(x0 + (int)((bi + TW / 2.0) * f), y0 + (int)((bj + TH / 2.0) * f)), best);
    }
}
