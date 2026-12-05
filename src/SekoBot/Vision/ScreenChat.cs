using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>
/// The game's own lines in the chat over the skill bar, read from the picture: the bag-full warning ("Envanterin
/// dolu. Eşyayı koyacak yer yok.") is written there in pure yellow (players' lines are turquoise, their names light
/// green). The line is known by its width and by how its yellow is spread from left to right (the shape of its
/// words), so another yellow line of the game isn't taken for it.
/// </summary>
internal static class ScreenChat
{
    /// <summary>Where the chat is (of the width / height).</summary>
    private const double Left = 0.2, Right = 0.76, Top = 0.8, Bottom = 0.96;

    /// <summary>The bag-full line's width (of the height) and its yellow from left to right in 32 parts (most: 1).</summary>
    private const double FullWidth = 0.29;
    private static readonly double[] FullShape =
    [
        0.86, 0.52, 0.6, 0.83, 0.38, 0.74, 0.57, 0.55, 0.24, 1.0, 0.64, 0.52, 0.36, 0.74, 0.71, 0.62,
        0.74, 0.57, 0.52, 0.57, 0.55, 0.6, 0.79, 0.48, 0.86, 0.29, 0.67, 0.74, 0.14, 0.67, 0.5, 0.71,
    ];

    private static bool Yellow(byte[] data, int i) =>
        data[i + 2] >= 150 && data[i + 1] >= 150 && data[i] <= 70 && Math.Abs(data[i + 2] - data[i + 1]) <= 40;

    /// <summary>Whether the chat shows the bag-full warning now.</summary>
    public static bool BagFull(Frame frame)
    {
        int w = frame.Width, h = frame.Height;
        if (w < 200 || h < 150)
            return false;
        int x0 = (int)(w * Left), x1 = (int)(w * Right), y0 = (int)(h * Top), y1 = Math.Min(h, (int)(h * Bottom));
        var data = frame.Data;
        // Rows with yellow in them, joined into lines (a row or two without between the letters' parts).
        var rows = new int[y1 - y0];
        for (int y = y0; y < y1; y++)
        {
            int row = y * frame.Stride;
            for (int x = x0; x < x1; x++)
                if (Yellow(data, row + x * 4))
                    rows[y - y0]++;
        }
        int lineH = Math.Max(3, h / 140);
        for (int r = 0; r < rows.Length;)
        {
            if (rows[r] < 3)
            {
                r++;
                continue;
            }
            int start = r, gap = 0;
            while (r < rows.Length && gap <= 2)
            {
                gap = rows[r] < 3 ? gap + 1 : 0;
                r++;
            }
            int end = r - gap;
            if (end - start >= lineH && IsFullLine(frame, x0, x1, y0 + start, y0 + end))
                return true;
        }
        return false;
    }

    private static bool IsFullLine(Frame frame, int x0, int x1, int top, int bottom)
    {
        var data = frame.Data;
        var columns = new int[x1 - x0];
        for (int y = top; y < bottom; y++)
        {
            int row = y * frame.Stride;
            for (int x = x0; x < x1; x++)
                if (Yellow(data, row + x * 4))
                    columns[x - x0]++;
        }
        int l = Array.FindIndex(columns, c => c > 0), r = Array.FindLastIndex(columns, c => c > 0);
        if (l < 0)
            return false;
        int width = r - l + 1;
        double want = FullWidth * frame.Height;
        if (width < want * 0.92 || width > want * 1.08)
            return false;
        int n = FullShape.Length;
        var shape = new double[n];
        for (int i = 0; i < n; i++)
            for (int x = l + i * width / n; x < l + (i + 1) * width / n; x++)
                shape[i] += columns[x];
        return Alike(shape, FullShape) >= 0.9;
    }

    /// <summary>How alike two shapes are (correlation, -1..1).</summary>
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
}
