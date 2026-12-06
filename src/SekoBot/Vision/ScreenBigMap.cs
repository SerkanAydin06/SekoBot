using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>
/// The game's M map ("Genel Görünüm Haritası") as it opens: known by its title plate (seen at 1190, 159 of 1558 ×
/// 1000, the picture under it at 1111–1374 × 190–542), the character shown on it as an orange arrow. The picture
/// covers the whole map, as the roads kept from it before (haritalar\[map].yollar.json / .png): a place on it is a
/// place in the map (the user: "m ile açılan büyük haritada oyuncu zaten gösteriliyor"). Never memory.
/// </summary>
internal static class ScreenBigMap
{
    /// <summary>The title's words ("Genel Görünüm Haritası") at a 1000 px high screen: 106 × 14 px, as 2 × 2 px blocks.</summary>
    private const int TitleLeft = 1190, TitleTop = 159, TitleW = 53, TitleH = 7, Block = 2;
    private static readonly double[] Title = [4,4,5,6,9,9,8,6,5,4,3,4,4,5,6,9,9,8,6,4,3,4,5,7,5,5,5,5,6,5,5,5,6,6,5,4,3,5,7,9,9,7,5,4,4,3,4,4,5,7,9,9,7,15,15,75,120,82,15,15,16,15,15,14,14,44,56,26,118,119,36,77,74,14,19,77,74,14,15,19,77,74,13,14,15,14,15,81,23,82,18,14,14,17,82,79,20,15,14,14,16,15,15,15,14,13,15,19,128,35,33,80,116,61,120,91,81,116,81,85,57,99,34,39,116,94,86,94,62,80,96,116,66,62,80,96,118,120,82,17,128,31,130,73,114,41,117,84,141,81,72,114,43,117,59,79,20,16,16,16,19,128,73,150,142,122,112,93,124,142,122,115,86,59,97,143,117,86,124,123,67,88,124,124,61,132,88,124,124,73,86,125,22,140,119,155,88,149,92,88,124,123,28,88,149,86,131,57,124,24,18,17,16,20,126,119,150,129,113,77,93,124,129,113,67,110,46,151,147,105,143,139,123,52,144,152,124,59,120,144,152,124,73,86,125,22,128,27,130,135,154,93,87,124,124,82,135,154,75,115,113,124,23,20,17,16,15,22,26,26,23,25,24,23,25,24,26,22,25,18,25,26,25,25,24,24,19,25,24,24,22,24,24,24,24,23,22,24,17,24,18,25,24,26,25,22,24,24,24,24,26,25,25,22,24,17,17,18,13,12,12,13,12,13,12,13,14,13,14,14,13,13,13,12,13,14,12,12,11,13,14,13,12,10,13,11,12,12,11,11,13,14,13,13,11,11,13,13,13,12,13,14,13,14,13,14,13,12,12,12,13];

    /// <summary>The picture from the title's words (at a 1000 px high screen).</summary>
    private const int PictureDx = -79, PictureDy = 31, PictureW = 263, PictureH = 352;
    /// <summary>The close button from the title's words.</summary>
    private const int CloseDx = 183, CloseDy = 6;
    /// <summary>The title this alike: the M map is open (seen 1.0 open; other screens at most 0.51).</summary>
    internal const double Alike = 0.85;
    /// <summary>Looked for this far round its usual place (the window moved a little).</summary>
    private const int Reach = 16;

    internal sealed record Seen(Rectangle Picture, Point Close, double Likeness);

    /// <summary>The M map open: its picture's place on the screen (null: not open).</summary>
    public static Seen? Find(Frame frame)
    {
        int w = frame.Width, h = frame.Height;
        if (w < 800 || h < 500)
            return null;
        double s = h / 1000.0;
        int x0 = (int)Math.Round(TitleLeft * s), y0 = (int)Math.Round(TitleTop * s), reach = (int)Math.Ceiling(Reach * s);
        double best = Alike;
        Point? at = null;
        // Every pixel tried: the words are sharp, a pixel off they are hardly alike (seen: the window a pixel up and
        // left, every second place looked at, the open map not found and closed by the key pressed again).
        for (int dy = -reach; dy <= reach; dy++)
            for (int dx = -reach; dx <= reach; dx++)
            {
                double like = Likeness(frame, x0 + dx, y0 + dy, s);
                if (like > best)
                    (best, at) = (like, new Point(x0 + dx, y0 + dy));
            }
        if (at is not { } t)
            return null;
        var guess = new Rectangle(t.X + (int)Math.Round(PictureDx * s), t.Y + (int)Math.Round(PictureDy * s),
            (int)Math.Round(PictureW * s), (int)Math.Round(PictureH * s));
        // The title's words repeat (the letters): it may be taken a few pixels off (seen 8 px). The picture's own
        // edges (the dark frame round it) put it right.
        var picture = Edges(frame, guess, (int)Math.Ceiling(20 * s));
        if (picture.Left < 0 || picture.Top < 0 || picture.Right > w || picture.Bottom > h)
            return null;
        return new Seen(picture, new Point(picture.Right - 1, picture.Top - (int)Math.Round(25 * s)), best);
    }

    /// <summary>The title's best likeness round its usual place, and where (to look into a miss).</summary>
    internal static (double Like, int X, int Y) BestTitle(Frame frame, int reach)
    {
        double s = frame.Height / 1000.0;
        int x0 = (int)Math.Round(TitleLeft * s), y0 = (int)Math.Round(TitleTop * s);
        (double, int, int) best = (0, 0, 0);
        for (int dy = -reach; dy <= reach; dy++)
            for (int dx = -reach; dx <= reach; dx++)
                if (Likeness(frame, x0 + dx, y0 + dy, s) is var like && like > best.Item1)
                    best = (like, x0 + dx, y0 + dy);
        return best;
    }

    /// <summary>Darker than this the frame round the picture; lighter than <see cref="Light"/> the picture (its middle's mean).</summary>
    private const double Dark = 45, Light = 55;

    /// <summary>The picture's edges looked for round the guess: dark frame on one side, the picture on the other.</summary>
    internal static Rectangle Edges(Frame frame, Rectangle guess, int reach)
    {
        double Column(int x)
        {
            if (x < 0 || x >= frame.Width)
                return 0;
            int y0 = guess.Top + guess.Height / 5, y1 = guess.Bottom - guess.Height / 5;
            double sum = 0;
            for (int y = Math.Max(0, y0); y < Math.Min(frame.Height, y1); y++)
                sum += Grey(frame, x, y);
            return sum / Math.Max(1, y1 - y0);
        }
        double Row(int y)
        {
            if (y < 0 || y >= frame.Height)
                return 0;
            int x0 = guess.Left + guess.Width / 6, x1 = guess.Right - guess.Width / 6;
            double sum = 0;
            for (int x = Math.Max(0, x0); x < Math.Min(frame.Width, x1); x++)
                sum += Grey(frame, x, y);
            return sum / Math.Max(1, x1 - x0);
        }
        // The first line of the picture (dark the 4 before it, light the 4 from it); -1: not found.
        int Start(int from, Func<int, double> line, int step)
        {
            int best = -1, bestFar = int.MaxValue;
            for (int i = from - reach; i <= from + reach; i++)
            {
                bool ok = true;
                for (int k = 1; k <= 4 && ok; k++)
                    ok = line(i - k * step) < Dark && line(i + (k - 1) * step) >= Light;
                if (ok && Math.Abs(i - from) < bestFar)
                    (best, bestFar) = (i, Math.Abs(i - from));
            }
            return best;
        }
        int left = Start(guess.Left, Column, 1), right = Start(guess.Right - 1, Column, -1);
        int top = Start(guess.Top, Row, 1), bottom = Start(guess.Bottom - 1, Row, -1);
        if (left < 0 || right < 0 || right - left < guess.Width * 0.8)
            (left, right) = (guess.Left, guess.Right - 1);
        if (top < 0 || bottom < 0 || bottom - top < guess.Height * 0.8)
            (top, bottom) = (guess.Top, guess.Bottom - 1);
        return Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
    }

    private static double Grey(Frame frame, int x, int y)
    {
        int k = y * frame.Stride + x * 4;
        return (frame.Data[k] + frame.Data[k + 1] + frame.Data[k + 2]) / 3.0;
    }

    private static double Likeness(Frame frame, int x0, int y0, double s)
    {
        double b = Block * s;
        if (x0 < 0 || y0 < 0 || x0 + TitleW * b >= frame.Width || y0 + TitleH * b >= frame.Height)
            return 0;
        var seen = new double[TitleW * TitleH];
        for (int j = 0; j < TitleH; j++)
            for (int i = 0; i < TitleW; i++)
            {
                double sum = 0;
                int n = 0;
                for (int y = (int)(y0 + j * b); y < (int)(y0 + (j + 1) * b); y++)
                    for (int x = (int)(x0 + i * b); x < (int)(x0 + (i + 1) * b); x++)
                    {
                        int k = y * frame.Stride + x * 4;
                        sum += (frame.Data[k] + frame.Data[k + 1] + frame.Data[k + 2]) / 3.0;
                        n++;
                    }
                seen[j * TitleW + i] = n > 0 ? sum / n : 0;
            }
        return Correlation(Title, seen);
    }

    private static double Correlation(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        double ma = a.Average(), mb = b.Average(), ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < a.Count; i++)
        {
            ab += (a[i] - ma) * (b[i] - mb);
            aa += (a[i] - ma) * (a[i] - ma);
            bb += (b[i] - mb) * (b[i] - mb);
        }
        return aa < 1 || bb < 1 ? 0 : ab / Math.Sqrt(aa * bb);
    }

    /// <summary>The character's arrow on the picture (the middle of its orange pixels; null: not seen).</summary>
    public static PointF? Arrow(Frame frame, Rectangle picture)
    {
        double sx = 0, sy = 0;
        int n = 0;
        for (int y = picture.Top; y < picture.Bottom; y++)
            for (int x = picture.Left; x < picture.Right; x++)
            {
                var (b, g, r) = frame.Pixel(x, y);
                if (r > 200 && g is > 120 and < 205 && b < 90)
                {
                    sx += x;
                    sy += y;
                    n++;
                }
            }
        return n < 5 || n > 400 ? null : new PointF((float)(sx / n), (float)(sy / n));
    }

    /// <summary>The picture in grey, cut into a few squares (to tell which map it is).</summary>
    internal const int ShapeW = 24, ShapeH = 32;

    public static double[] Shape(Frame frame, Rectangle picture)
    {
        var shape = new double[ShapeW * ShapeH];
        for (int j = 0; j < ShapeH; j++)
            for (int i = 0; i < ShapeW; i++)
            {
                int xa = picture.Left + i * picture.Width / ShapeW, xb = picture.Left + (i + 1) * picture.Width / ShapeW;
                int ya = picture.Top + j * picture.Height / ShapeH, yb = picture.Top + (j + 1) * picture.Height / ShapeH;
                double sum = 0;
                int n = 0;
                for (int y = ya; y < yb; y++)
                    for (int x = xa; x < xb; x++)
                    {
                        var (b, g, r) = frame.Pixel(x, y);
                        sum += 0.299 * r + 0.587 * g + 0.114 * b;
                        n++;
                    }
                shape[j * ShapeW + i] = n > 0 ? sum / n : 0;
            }
        return shape;
    }

    /// <summary>A map's picture kept before (haritalar\[map].yollar.png) as <see cref="Shape"/> (null: none).</summary>
    public static double[]? ShapeOfFile(string png)
    {
        try
        {
            using var bitmap = new Bitmap(png);
            var shape = new double[ShapeW * ShapeH];
            for (int j = 0; j < ShapeH; j++)
                for (int i = 0; i < ShapeW; i++)
                {
                    int xa = i * bitmap.Width / ShapeW, xb = (i + 1) * bitmap.Width / ShapeW;
                    int ya = j * bitmap.Height / ShapeH, yb = (j + 1) * bitmap.Height / ShapeH;
                    double sum = 0;
                    int n = 0;
                    for (int y = ya; y < yb; y++)
                        for (int x = xa; x < xb; x++)
                        {
                            var c = bitmap.GetPixel(x, y);
                            sum += 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
                            n++;
                        }
                    shape[j * ShapeW + i] = n > 0 ? sum / n : 0;
                }
            return shape;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Two map pictures this alike are the same map (seen: 0.99 the same, 0.38 mirrored, ~0 a game screen).</summary>
    internal const double SameMap = 0.8;

    public static double Alikeness(double[] a, double[] b) => Correlation(a, b);
}
