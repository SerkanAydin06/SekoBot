using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>What the bars on screen show (0..1); null: the bar wasn't found.</summary>
/// <param name="Target">The selected mob's HP; 0 when no mob is selected (its bar isn't shown).</param>
internal readonly record struct BarReading(double? Hp, double? Mp, double Target, Rectangle? HpArea, Rectangle? MpArea, Rectangle? TargetArea);

/// <summary>
/// Reads the character's HP and MP and the selected mob's HP from the picture alone (no memory): the game's bars are
/// found by their colours wherever they sit, at any window size.
/// <list type="bullet">
/// <item>HP (bottom left): red, the empty part teal.</item>
/// <item>MP (under it): blue, the empty part dark navy.</item>
/// <item>The selected mob (top middle): red, the empty part dark maroon; not shown with nothing selected.</item>
/// </list>
/// The numbers written over the bars ("304/836") hide some columns: the fill is where the full colour gives way to
/// the empty one, not a count of coloured columns.
/// </summary>
internal static class ScreenBars
{
    private enum Kind { Hp, Mp, Target }

    public static BarReading Read(Frame frame)
    {
        int w = frame.Width, h = frame.Height;
        if (w < 200 || h < 150)
            return new(null, null, 0, null, null, null);
        var own = new Rectangle(0, (int)(h * 0.82), (int)(w * 0.40), h - (int)(h * 0.82));
        var top = new Rectangle((int)(w * 0.25), 0, (int)(w * 0.50), (int)(h * 0.20));
        var hp = Find(frame, own, Kind.Hp);
        // MP lies right under HP, as wide (the blue ring of the badge left of them is no part of it).
        var mp = Find(frame, hp is { Area: var a } ? Rectangle.FromLTRB(Math.Max(0, a.Left - 2), a.Bottom, Math.Min(w, a.Right + 2), own.Bottom) : own, Kind.Mp);
        var target = Find(frame, top, Kind.Target);
        return new(hp?.Fill, mp?.Fill, target?.Fill ?? 0, hp?.Area, mp?.Area, target?.Area);
    }

    /// <summary>1: the bar's full colour; 2: its empty colour; 0: neither (text, frame, ground).</summary>
    private static int Classify(Kind kind, byte r, byte g, byte b) => kind switch
    {
        Kind.Hp => Red(r, g, b) ? 1 : r <= 12 && g >= 40 && b * 10 >= g * 6 && b <= g + 4 ? 2 : 0,
        Kind.Mp => b >= 90 && r * 100 <= b * 15 && g * 100 >= b * 30 && g * 100 <= b * 90 ? 1
            : r is >= 8 and <= 40 && b <= 75 && b >= r + 15 && g >= r && g < b ? 2 : 0,
        _ => Red(r, g, b) ? 1 : r is >= 35 and <= 80 && g >= 10 && r * 10 >= g * 15 && r * 10 >= b * 15 && Math.Abs(g - b) <= 14 ? 2 : 0,
    };

    private static bool Red(byte r, byte g, byte b) => r >= 45 && g * 5 < r && b * 5 < r;

    /// <summary>The bar of this kind in the area, and how full it is.</summary>
    private static (Rectangle Area, double Fill)? Find(Frame frame, Rectangle area, Kind kind)
    {
        int w = frame.Width;
        int minRun = Math.Max(40, w / 22);          // a bar is long (1558 wide: 70 px)
        int gapMost = Math.Max(8, frame.Height / 45); // the numbers written over it
        var data = frame.Data;
        // Each row: the longest stretch of the bar's two colours (small gaps allowed).
        var rows = new List<(int Y, int Left, int Right)>();
        for (int y = area.Top; y < area.Bottom; y++)
        {
            int row = y * frame.Stride, bestL = 0, bestR = -1;
            int start = -1, last = -1, hits = 0;
            for (int x = area.Left; x < area.Right; x++)
            {
                int i = row + x * 4;
                if (Classify(kind, data[i + 2], data[i + 1], data[i]) != 0)
                {
                    if (start < 0 || x - last > gapMost)
                    {
                        start = x;
                        hits = 0;
                    }
                    last = x;
                    hits++;
                    if (last - start > bestR - bestL && hits * 10 >= (last - start + 1) * 6)
                        (bestL, bestR) = (start, last);
                }
            }
            if (bestR - bestL + 1 >= minRun)
                rows.Add((y, bestL, bestR));
        }
        if (rows.Count == 0)
            return null;
        // The bar: the tallest band of such rows lying over each other (a bar is a few px to ~20 px tall).
        List<(int Y, int Left, int Right)> best = [], band = [];
        foreach (var r in rows)
        {
            if (band.Count > 0 && (r.Y != band[^1].Y + 1 || Math.Abs(r.Left - band[^1].Left) > gapMost * 2 && Math.Abs(r.Right - band[^1].Right) > gapMost * 2))
            {
                if (Weight(band) > Weight(best))
                    best = band;
                band = [];
            }
            band.Add(r);
        }
        if (Weight(band) > Weight(best))
            best = band;
        if (best.Count < 2 || best.Count > Math.Max(30, frame.Height / 30))
            return null;
        // The rows' middle ends (a rounded end or the frame's shading cuts a row or two short).
        int left = best.Select(r => r.Left).OrderBy(v => v).ElementAt(best.Count / 2);
        int right = best.Select(r => r.Right).OrderBy(v => v).ElementAt(best.Count / 2);
        if (right - left + 1 < minRun)
            return null;
        var rect = Rectangle.FromLTRB(left, best[0].Y, right + 1, best[^1].Y + 1);
        // Per column: full or empty by most of the rows; the fill is where full gives way to empty.
        int width = rect.Width;
        var score = new int[width];
        for (int x = 0; x < width; x++)
        {
            int full = 0, empty = 0;
            for (int y = rect.Top; y < rect.Bottom; y++)
            {
                int i = y * frame.Stride + (rect.Left + x) * 4;
                switch (Classify(kind, data[i + 2], data[i + 1], data[i]))
                {
                    case 1: full++; break;
                    case 2: empty++; break;
                }
            }
            score[x] = Math.Sign(full - empty);
        }
        // The split maximising full columns on its left and empty ones on its right.
        int sum = 0, bestSum = 0, split = 0;
        for (int x = 0; x < width; x++)
        {
            sum += score[x];
            if (sum > bestSum)
                (bestSum, split) = (sum, x + 1);
        }
        return (rect, (double)split / width);
    }

    private static int Weight(List<(int Y, int Left, int Right)> band) => band.Sum(r => r.Right - r.Left + 1);
}
