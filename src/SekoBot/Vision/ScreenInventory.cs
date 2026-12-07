using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>
/// The inventory window (I) as the game draws it (at its usual place, its right side near the screen's right edge):
/// 4 pages (I–IV) of 6 × 8 slots, 58 px each at a 1000 px high screen. An empty slot is plain dark (no picture in it,
/// seen: its inside all 17–24 bright, hardly changing); a filled one has an item's picture (big items fill 2–3 slots
/// one under the other).
/// </summary>
internal static class ScreenInventory
{
    public const int Columns = 6, Rows = 8, Pages = 4;
    /// <summary>At a 1000 px high screen: the first slot's corner from the right edge / the top, a slot's size, the page buttons.</summary>
    private const int GridRight = 390, GridTop = 318, Slot = 58, TabsTop = 282;
    private static readonly int[] TabsRight = [303, 244, 187, 128];

    private static double Scale(int h) => h / 1000.0;

    /// <summary>The top left corner of a slot.</summary>
    public static Point Corner(int width, int height, int row, int column)
    {
        double s = Scale(height);
        // The rows are 58.2 apart, not 58 (measured on the slots' lines: 490, 548, 606, 664, 723, 781): with 58 the
        // lower rows were cut a pixel or two off, the same item's picture differed from slot to slot and was never
        // known again (the user: "envanterdeki itemleri hala öğrenmemiş").
        return new Point(width - (int)Math.Round((GridRight - column * Slot) * s), (int)Math.Round((GridTop + row * RowPitch) * s));
    }

    private const double RowPitch = 58.2;

    /// <summary>A slot's middle (where it is pointed at / clicked).</summary>
    public static Point Middle(int width, int height, int row, int column)
    {
        var c = Corner(width, height, row, column);
        int half = (int)Math.Round(Slot * Scale(height) / 2);
        return new Point(c.X + half, c.Y + half);
    }

    /// <summary>A page button (0: I … 3: IV).</summary>
    public static Point Tab(int width, int height, int page) =>
        new(width - (int)Math.Round(TabsRight[page] * Scale(height)), (int)Math.Round(TabsTop * Scale(height)));

    /// <summary>
    /// The page shown (0: I … 3: IV; null: not told): its button ringed green (seen on every saved inventory: 7–10% of
    /// the pixels round the shown one's middle green, none round the others').
    /// </summary>
    public static int? ShownPage(Frame frame)
    {
        int w = frame.Width, h = frame.Height;
        if (w < 600 || h < 500)
            return null;
        double s = Scale(h);
        int r = (int)Math.Round(24 * s);
        int? shown = null;
        for (int page = 0; page < Pages; page++)
        {
            var c = Tab(w, h, page);
            int green = 0, all = 0;
            for (int y = Math.Max(0, c.Y - r); y < Math.Min(h, c.Y + r); y++)
                for (int x = Math.Max(0, c.X - r); x < Math.Min(w, c.X + r); x++)
                {
                    int i = y * frame.Stride + x * 4;
                    int b = frame.Data[i], g = frame.Data[i + 1], red = frame.Data[i + 2];
                    all++;
                    if (g > red + 25 && g > b + 10)
                        green++;
                }
            double share = all == 0 ? 0 : green / (double)all;
            if (share >= 0.03)
            {
                if (shown != null)
                    return null; // two lit: not told
                shown = page;
            }
            else if (share >= 0.015)
                return null; // half lit: changing
        }
        return shown;
    }

    private static double Light(Frame f, int x, int y)
    {
        int i = y * f.Stride + x * 4;
        return (f.Data[i] + f.Data[i + 1] + f.Data[i + 2]) / 3.0;
    }

    /// <summary>The window's title plate ("Envanter"): 162 × 24 px from (right − 296, 158) at a 1000 px high screen, kept
    /// as 3 × 3 px blocks (54 × 8) of its lightness.</summary>
    private const int TitleRight = 296, TitleTop = 158, TitleW = 54, TitleH = 8, Block = 3;
    private static readonly double[] Title = [47,32,21,23,33,32,30,30,30,31,32,34,33,32,30,30,31,34,37,36,37,33,32,32,34,35,34,33,31,33,35,38,36,36,32,31,29,32,33,33,34,31,31,29,28,34,28,29,32,33,23,21,32,47,33,8,12,12,12,12,12,14,15,14,13,13,12,13,14,15,71,103,96,24,14,14,15,15,14,13,14,15,14,14,18,70,25,13,12,12,13,14,12,13,13,14,14,14,13,12,14,14,12,12,12,12,8,33,11,13,13,12,13,14,16,15,15,15,14,14,15,14,15,20,143,69,64,52,103,85,70,29,68,63,102,45,74,103,62,146,96,54,102,58,59,91,22,14,14,14,15,15,16,16,16,15,14,13,12,13,13,11,11,12,12,14,14,15,15,16,16,16,15,16,16,15,15,20,143,136,109,86,107,142,114,74,141,49,80,133,142,60,144,143,57,143,76,146,144,56,23,16,16,15,16,16,15,15,15,16,15,14,14,12,12,11,12,11,13,14,14,15,15,16,16,16,17,17,16,15,16,20,143,37,35,86,90,125,60,135,131,141,104,138,140,35,140,140,34,148,103,83,140,27,16,16,16,17,17,16,15,15,16,16,15,14,14,13,11,12,10,12,14,15,14,14,15,16,17,16,14,15,16,16,15,20,107,135,125,69,71,95,45,131,69,103,128,104,105,35,105,90,119,92,128,85,105,27,16,16,15,15,17,16,16,15,16,16,14,14,15,14,12,10,25,13,14,12,13,15,16,16,16,14,15,14,15,16,16,15,22,23,22,22,20,20,20,22,21,21,23,22,22,19,21,20,22,21,23,21,21,18,15,15,14,14,16,17,16,16,16,16,15,13,12,14,13,25,43,14,9,7,9,8,8,9,8,8,10,10,11,10,11,9,8,9,10,11,9,9,10,10,11,11,11,10,10,10,9,11,10,10,8,8,10,10,11,11,10,8,8,9,8,8,8,9,8,9,7,9,14,43];

    /// <summary>Whether the window is open: its title plate where it should be (seen: 1.0 open, under 0.01 closed).</summary>
    public static bool Open(Frame frame)
    {
        int w = frame.Width, h = frame.Height;
        if (w < 600 || h < 500)
            return false;
        double s = Scale(h);
        int x0 = w - (int)Math.Round(TitleRight * s), y0 = (int)Math.Round(TitleTop * s);
        // The usual place, else a few pixels round it (the game's windows were seen a pixel off).
        if (TitleAt(frame, x0, y0, s) >= 0.8)
            return true;
        for (int dy = -3; dy <= 3; dy++)
            for (int dx = -3; dx <= 3; dx++)
                if ((dx != 0 || dy != 0) && TitleAt(frame, x0 + dx, y0 + dy, s) >= 0.8)
                    return true;
        return false;
    }

    private static double TitleAt(Frame frame, int x0, int y0, double s)
    {
        int w = frame.Width, h = frame.Height;
        double b = Block * s;
        var seen = new double[TitleW * TitleH];
        for (int j = 0; j < TitleH; j++)
            for (int i = 0; i < TitleW; i++)
            {
                double sum = 0;
                int n = 0;
                for (int dy = 0; dy < (int)Math.Max(1, b); dy++)
                    for (int dx = 0; dx < (int)Math.Max(1, b); dx++)
                    {
                        int x = x0 + (int)(i * b) + dx, y = y0 + (int)(j * b) + dy;
                        if (x < 0 || y < 0 || x >= w || y >= h)
                            continue;
                        sum += Light(frame, x, y);
                        n++;
                    }
                seen[j * TitleW + i] = n == 0 ? 0 : sum / n;
            }
        return Alike(seen, Title);
    }

    private static double Alike(double[] a, double[] b)
    {
        double ma = a.Average(), mb = b.Average(), ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < a.Length; i++)
        {
            ab += (a[i] - ma) * (b[i] - mb);
            aa += (a[i] - ma) * (a[i] - ma);
            bb += (b[i] - mb) * (b[i] - mb);
        }
        return aa <= 0 || bb <= 0 ? 0 : ab / Math.Sqrt(aa * bb);
    }

    private static double MinAlong(Frame f, int from, int to, int at, bool across)
    {
        double least = 255;
        for (int v = from; v < to; v++)
        {
            int x = across ? v : at, y = across ? at : v;
            if (x < 0 || y < 0 || x >= f.Width || y >= f.Height)
                continue;
            least = Math.Min(least, Light(f, x, y));
        }
        return least;
    }

    /// <summary>Whether a slot of the page shown is empty (its inside plain dark).</summary>
    public static bool Empty(Frame frame, int row, int column)
    {
        int w = frame.Width, h = frame.Height;
        double s = Scale(h);
        var c = Corner(w, h, row, column);
        int pad = (int)Math.Round(8 * s), size = (int)Math.Round(Slot * s) - 2 * pad;
        double sum = 0, sq = 0, most = 0;
        int n = 0;
        for (int y = c.Y + pad; y < c.Y + pad + size; y += 2)
            for (int x = c.X + pad; x < c.X + pad + size; x += 2)
            {
                if (x >= w || y >= h)
                    continue;
                double l = Light(frame, x, y);
                sum += l;
                sq += l * l;
                most = Math.Max(most, l);
                n++;
            }
        if (n == 0)
            return false;
        double mean = sum / n, sd = Math.Sqrt(Math.Max(0, sq / n - mean * mean));
        return mean < 32 && sd < 5 && most < 40;
    }

    /// <summary>A slot of a page not bought (plain grey, lighter than an empty one; seen: 40–42 bright, hardly changing).</summary>
    public static bool Locked(Frame frame, int row, int column)
    {
        var (mean, sd, most) = Stats(frame, row, column);
        return mean is > 32 and < 55 && sd < 3 && most < 60;
    }

    private static (double Mean, double Sd, double Most) Stats(Frame frame, int row, int column)
    {
        int w = frame.Width, h = frame.Height;
        double s = Scale(h);
        var c = Corner(w, h, row, column);
        int pad = (int)Math.Round(8 * s), size = (int)Math.Round(Slot * s) - 2 * pad;
        double sum = 0, sq = 0, most = 0;
        int n = 0;
        for (int y = c.Y + pad; y < c.Y + pad + size; y += 2)
            for (int x = c.X + pad; x < c.X + pad + size; x += 2)
            {
                if (x >= w || y >= h)
                    continue;
                double l = Light(frame, x, y);
                sum += l;
                sq += l * l;
                most = Math.Max(most, l);
                n++;
            }
        if (n == 0)
            return (0, 0, 0);
        double mean = sum / n;
        return (mean, Math.Sqrt(Math.Max(0, sq / n - mean * mean)), most);
    }

    /// <summary>A slot's picture, small (6 × 6 blocks of its lightness): an item seen before is known again by it.</summary>
    public static double[] Picture(Frame frame, int row, int column)
    {
        int w = frame.Width, h = frame.Height;
        double s = Scale(h);
        var c = Corner(w, h, row, column);
        int pad = (int)Math.Round(4 * s), size = (int)Math.Round(Slot * s) - 2 * pad, b = Math.Max(1, size / 6);
        var pic = new double[36];
        for (int j = 0; j < 6; j++)
            for (int i = 0; i < 6; i++)
            {
                double sum = 0;
                int n = 0;
                for (int y = c.Y + pad + j * b; y < c.Y + pad + (j + 1) * b; y++)
                    for (int x = c.X + pad + i * b; x < c.X + pad + (i + 1) * b; x++)
                        if (x < w && y < h)
                        {
                            sum += Light(frame, x, y);
                            n++;
                        }
                pic[j * 6 + i] = n == 0 ? 0 : sum / n;
            }
        return pic;
    }

    /// <summary>Two slot pictures alike (the same item; its glow moves a little).</summary>
    public static bool Same(double[] a, double[] b)
    {
        double ma = a.Average(), mb = b.Average();
        if (Math.Abs(ma - mb) > 12)
            return false;
        double ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < a.Length; i++)
        {
            ab += (a[i] - ma) * (b[i] - mb);
            aa += (a[i] - ma) * (a[i] - ma);
            bb += (b[i] - mb) * (b[i] - mb);
        }
        return aa > 0 && bb > 0 && ab / Math.Sqrt(aa * bb) >= 0.9;
    }

    /// <summary>A page not opened yet (its slots grey, locked: the 3rd and 4th need an upgrade).</summary>
    public static bool PageLocked(Frame frame)
    {
        if (!Open(frame))
            return false;
        int locked = 0;
        for (int r = 0; r < Rows; r++)
            for (int k = 0; k < Columns; k++)
                if (Locked(frame, r, k))
                    locked++;
        return locked >= Rows * Columns * 3 / 4;
    }

    /// <summary>The page shown: which slots are empty (row, column) — null when the window isn't open.</summary>
    public static bool[,]? Read(Frame frame)
    {
        if (!Open(frame))
            return null;
        var empty = new bool[Rows, Columns];
        for (int r = 0; r < Rows; r++)
            for (int k = 0; k < Columns; k++)
                empty[r, k] = Empty(frame, r, k);
        return empty;
    }

    public static int Free(bool[,] empty)
    {
        int n = 0;
        foreach (bool e in empty)
            if (e)
                n++;
        return n;
    }
}
