using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>
/// The menu the game opens when an item in the inventory is clicked (left of the inventory, at the bottom): the
/// item's picture, its name in yellow, and three buttons "Kullan", "Yere At", "Kıyasla". Known by its buttons' row.
/// </summary>
internal static class ScreenItemMenu
{
    /// <summary>The buttons' row: 192 × 60 px from (right − 628, 840) at a 1000 px high screen, as 3 × 3 px blocks (64 × 20).</summary>
    private const int RowRight = 628, RowTop = 840, RowW = 64, RowH = 20, Block = 3;
    private static readonly double[] Row = [11,11,9,11,17,65,89,89,94,69,108,90,46,12,11,11,10,9,10,9,10,11,10,9,9,10,9,15,89,116,85,94,53,93,98,79,15,8,8,9,7,7,7,8,8,6,7,6,7,7,16,52,91,99,57,88,87,105,77,16,8,8,7,8,12,11,12,30,125,94,70,36,28,15,41,64,116,118,14,10,11,10,9,9,9,11,11,11,11,10,44,160,89,60,17,28,21,23,65,105,117,17,8,9,8,7,7,7,7,7,7,7,7,17,135,95,67,33,17,20,27,64,90,130,43,8,7,8,10,13,13,90,81,45,10,15,18,16,17,9,45,130,110,11,10,11,11,11,11,11,12,11,11,32,125,86,27,16,24,26,24,22,9,33,84,88,14,8,8,7,6,6,7,8,7,7,10,82,86,37,9,14,19,19,17,7,34,87,116,14,8,8,12,12,74,94,34,15,24,30,50,61,136,63,10,44,86,47,11,12,11,11,12,12,11,12,10,73,93,24,22,31,27,46,39,27,22,13,24,86,48,9,9,7,7,7,7,7,6,7,77,92,32,58,71,70,22,30,61,66,58,35,81,66,7,8,12,19,86,34,11,19,42,34,57,106,83,70,16,7,54,61,12,13,13,12,13,12,11,11,27,77,22,11,22,44,83,90,107,44,34,18,6,51,69,11,8,8,7,7,7,8,7,12,84,51,30,46,63,76,66,55,65,54,54,42,27,68,26,9,12,45,40,31,15,19,33,105,124,98,71,54,54,9,25,57,18,13,12,12,12,11,10,12,49,42,19,20,21,118,133,145,146,127,74,15,9,16,64,10,9,9,8,7,7,8,7,46,42,28,19,23,132,52,77,105,86,166,102,36,25,41,51,9,10,95,41,5,13,38,66,67,143,162,133,107,23,12,33,60,66,11,10,10,10,10,11,23,103,46,9,16,21,81,136,155,170,136,34,16,12,20,57,87,8,8,8,8,8,8,7,91,27,6,22,101,93,27,93,90,23,107,39,39,4,49,86,8,34,91,75,6,17,24,106,89,147,134,142,177,48,37,26,52,74,15,10,9,9,9,10,16,52,45,8,16,19,53,87,116,136,79,18,21,11,17,40,27,17,8,8,8,9,8,31,82,60,5,20,74,62,45,125,81,50,87,49,54,6,83,69,35,10,32,23,13,43,111,52,86,144,143,142,78,43,13,36,39,23,11,13,13,11,12,12,11,38,32,12,11,34,48,68,98,103,88,17,18,10,24,55,26,9,9,9,8,8,8,7,28,27,18,21,50,46,32,57,55,64,41,37,41,16,25,45,8,12,28,43,57,63,105,74,51,76,106,110,68,35,21,39,51,12,12,10,11,11,12,11,10,33,55,40,18,24,60,74,74,70,93,22,23,16,38,65,10,9,9,8,8,9,9,8,27,44,44,37,46,62,50,54,56,63,57,49,43,49,57,29,8,10,13,56,80,50,41,74,64,79,75,57,40,34,65,73,34,11,11,12,12,13,11,12,10,13,60,66,52,29,35,72,73,77,72,38,28,70,70,30,8,9,9,8,8,9,9,7,10,56,59,53,66,63,56,28,28,49,68,61,56,64,56,10,9,10,11,32,74,88,75,64,38,45,41,45,40,80,82,47,22,13,13,11,12,12,12,11,9,10,34,84,95,59,34,38,43,40,40,36,76,87,70,20,10,11,9,8,8,9,8,8,9,34,85,99,72,39,44,47,56,42,42,69,107,87,38,8,8,11,14,13,25,69,91,97,112,115,106,121,89,87,52,30,15,14,13,13,12,12,10,12,11,11,10,30,64,80,78,124,110,97,106,69,81,61,18,10,10,11,9,10,9,8,9,8,9,7,34,76,79,95,130,92,106,131,92,70,85,22,9,9,9,55,68,16,22,47,63,83,131,147,120,105,91,57,31,19,26,62,57,12,12,12,12,14,68,70,35,42,53,67,71,108,141,128,104,61,57,46,42,51,65,53,10,8,8,8,11,42,25,31,31,47,72,94,128,154,135,125,97,76,49,29,23,43,27,83,92,82,89,104,110,109,82,66,68,87,110,114,106,86,78,99,66,52,11,9,11,73,33,12,22,26,29,31,44,40,96,32,47,33,28,27,23,20,11,49,65,9,9,8,102,71,50,52,61,69,76,79,68,68,64,63,79,74,70,62,59,54,57,23,7,6,54,65,10,15,19,62,47,12,11,9,10,12,10,10,26,41,11,10,11,59,9,23,50,65,11,12,17,14,14,12,13,13,79,17,33,14,15,25,66,9,9,9,22,33,9,55,38,38,11,13,13,8,12,9,9,54,9,10,9,12,12,4,12,11,161,84,72,10,83,98,83,88,68,98,111,12,13,7,33,53,13,14,12,58,8,15,113,94,79,100,72,83,78,100,15,13,122,82,139,38,13,26,69,11,10,9,40,28,12,117,129,18,82,53,78,88,68,89,63,98,64,95,13,8,5,4,6,8,135,117,96,37,109,98,104,110,123,100,85,22,12,11,31,54,12,12,10,54,8,12,78,31,141,105,110,11,141,105,22,73,117,140,102,16,10,25,69,10,9,10,30,27,9,126,108,43,81,132,88,110,123,86,103,98,108,148,10,11,4,28,11,9,38,37,32,74,43,43,39,79,44,37,32,14,8,8,27,51,12,11,13,75,14,15,31,19,42,73,39,16,53,78,12,42,9,41,34,40,10,37,60,11,11,10,55,37,12,38,16,46,32,107,15,83,53,59,54,38,55,67,11,9,18,68,59,63,81,85,91,99,112,134,106,111,96,87,86,78,65,53,72,21,15,11,13,29,76,62,45,37,39,41,50,65,120,76,57,40,36,32,35,52,60,63,18,10,9,11,28,83,40,34,29,35,36,50,68,115,103,66,47,38,30,27,37,46,71];
    private static readonly Rectangle NameBox = new(920, 802, 210, 26);
    /// <summary>The "Yere At" button (from the right edge / top).</summary>
    private const int ThrowRight = 533, ThrowTop = 868;

    public static bool Open(Frame frame) => Look.Alike(frame, frame.Width - (int)Math.Round(RowRight * frame.Height / 1000.0), RowTop, RowW, RowH, Block, Row) >= 0.8;

    /// <summary>"Hayır" of the throw question ("Bu nesneyi gerçekten düşürmek istiyor musun?"; seen at 881, 570 of 1558 × 1000:
    /// the question stands in the middle).</summary>
    public static Point NoButton(int width, int height) =>
        new(width / 2 + (int)Math.Round(102 * height / 1000.0), (int)Math.Round(570 * height / 1000.0));

    /// <summary>"Evet" of the throw question (seen at 678, 570 of 1558 × 1000).</summary>
    public static Point YesButton(int width, int height) =>
        new(width / 2 - (int)Math.Round(101 * height / 1000.0), (int)Math.Round(570 * height / 1000.0));

    public static Point ThrowButton(int width, int height) =>
        new(width - (int)Math.Round(ThrowRight * height / 1000.0), (int)Math.Round(ThrowTop * height / 1000.0));

    /// <summary>
    /// The name's yellow writing as a short sign (its yellow pixels column by column): a menu still showing the item
    /// before (the menu stands in the same place for every item) told from a new one.
    /// </summary>
    public static int[] NameSign(Frame frame)
    {
        double s = frame.Height / 1000.0;
        int shift = frame.Width - 1558;
        int x0 = (int)Math.Round((NameBox.X + shift / s) * s), y0 = (int)Math.Round(NameBox.Y * s);
        int w = (int)Math.Round(NameBox.Width * s), h = (int)Math.Round(NameBox.Height * s);
        var sign = new int[Math.Max(0, w)];
        var d = frame.Data;
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
            {
                int px = x0 + x, py = y0 + y;
                if (px < 0 || py < 0 || px >= frame.Width || py >= frame.Height)
                    continue;
                int i = py * frame.Stride + px * 4;
                byte b = d[i], g = d[i + 1], r = d[i + 2];
                if (r >= 150 && g >= 110 && b < 110 && r > b + 60)
                    sign[x]++;
            }
        return sign;
    }

    /// <summary>Two signs of the same writing (a few pixels may differ: the scene behind the menu shows through).</summary>
    public static bool SameName(int[] a, int[] b)
    {
        if (a.Length != b.Length)
            return false;
        int apart = 0, all = 0;
        for (int i = 0; i < a.Length; i++)
        {
            apart += Math.Abs(a[i] - b[i]);
            all += a[i] + b[i];
        }
        return all == 0 || apart * 20 <= all; // within 5%
    }

    /// <summary>The name's piece (its yellow writing) for the text reader; the box is placed for a 1558 px wide screen.</summary>
    public static Piece Name(Frame frame)
    {
        double s = frame.Height / 1000.0;
        int shift = frame.Width - 1558;
        return Text.Cut(frame, NameBox with { X = NameBox.X + (int)Math.Round(shift / s) }, 3, yellow: true);
    }
}

/// <summary>A fixed picture of the game's windows compared with the screen (blocks of lightness, correlation).</summary>
internal static class Look
{
    /// <param name="x0">Left, in screen pixels.</param><param name="top">Top, at a 1000 px high screen.</param>
    public static double Alike(Frame frame, int x0, int top, int cols, int rows, int block, double[] want)
    {
        int w = frame.Width, h = frame.Height;
        double s = h / 1000.0, b = block * s;
        int y0 = (int)Math.Round(top * s), size = (int)Math.Max(1, b);
        var seen = new double[cols * rows];
        for (int j = 0; j < rows; j++)
            for (int i = 0; i < cols; i++)
            {
                double sum = 0;
                int n = 0;
                for (int dy = 0; dy < size; dy++)
                    for (int dx = 0; dx < size; dx++)
                    {
                        int x = x0 + (int)(i * b) + dx, y = y0 + (int)(j * b) + dy;
                        if (x < 0 || y < 0 || x >= w || y >= h)
                            continue;
                        int k = y * frame.Stride + x * 4;
                        sum += (frame.Data[k] + frame.Data[k + 1] + frame.Data[k + 2]) / 3.0;
                        n++;
                    }
                seen[j * cols + i] = n == 0 ? 0 : sum / n;
            }
        double ma = seen.Average(), mb = want.Average(), ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < seen.Length; i++)
        {
            ab += (seen[i] - ma) * (want[i] - mb);
            aa += (seen[i] - ma) * (seen[i] - ma);
            bb += (want[i] - mb) * (want[i] - mb);
        }
        return aa <= 0 || bb <= 0 ? 0 : ab / Math.Sqrt(aa * bb);
    }
}
