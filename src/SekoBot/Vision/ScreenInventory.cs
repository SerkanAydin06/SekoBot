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
        return new Point(width - (int)Math.Round((GridRight - column * Slot) * s), (int)Math.Round((GridTop + row * Slot) * s));
    }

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

    private static double Light(Frame f, int x, int y)
    {
        int i = y * f.Stride + x * 4;
        return (f.Data[i] + f.Data[i + 1] + f.Data[i + 2]) / 3.0;
    }

    /// <summary>Whether the window is open: the thin dark lines between its slots are where they should be
    /// (seen: 66 of 110 places with the window open, at most 29 without).</summary>
    public static bool Open(Frame frame)
    {
        int w = frame.Width, h = frame.Height;
        if (w < 600 || h < 500)
            return false;
        double s = Scale(h);
        int reach = Math.Max(3, (int)Math.Round(4 * s)), half = (int)Math.Round(Slot * s / 2), dark = 0, all = 0;
        for (int r = 0; r < Rows; r++)
            for (int k = 0; k <= Columns; k++)
            {
                var c = Corner(w, h, r, k);
                all++;
                if (MinAlong(frame, c.X - reach, c.X + reach, c.Y + half, true) < 12)
                    dark++;
            }
        for (int r = 0; r <= Rows; r++)
            for (int k = 0; k < Columns; k++)
            {
                var c = Corner(w, h, r, k);
                all++;
                if (MinAlong(frame, c.Y - reach, c.Y + reach, c.X + half, false) < 12)
                    dark++;
            }
        return dark >= all / 2;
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
