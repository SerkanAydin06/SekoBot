using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>
/// An inventory slot's item by its picture: the slot's inside as 10 × 10 colour cells (the corner where the game writes
/// the count or the "+N" left out: it changes, the picture not), less an empty slot's. Two pictures of the same item
/// in any slot are nearly the same (seen: 0.01 apart); different items 0.15 and more.
/// </summary>
internal static class ScreenItemIcon
{
    public const int Cells = 10;
    private const double From = 0.12, Span = 0.76;
    /// <summary>The same item at most this far apart (by <see cref="Apart"/>).</summary>
    public const double Alike = 0.09;

    /// <summary>An empty slot's picture (as last seen: every empty slot looks the same).</summary>
    private static float[]? _empty;

    private static bool Masked(int i, int j)
    {
        double step = Span / Cells, fx = From + i * step, fy = From - 0.04 + j * step;
        return fx + step > 0.45 && fy + step > 0.62;
    }

    /// <summary>The slot's picture (r, g, b of each cell, row by row).</summary>
    public static float[] Print(Frame frame, int row, int column) => Print(frame, row, column, 0, 0);

    /// <summary>
    /// The slot's picture and the same taken a pixel off each way (the game puts each slot's item on whole pixels, the
    /// slots are 58.2 apart: the same item can stand a pixel higher in one slot than in another). The first is the slot's own.
    /// </summary>
    public static float[][] Prints(Frame frame, int row, int column)
    {
        var all = new List<float[]> { Print(frame, row, column) };
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if (dx != 0 || dy != 0)
                    all.Add(Print(frame, row, column, dx, dy));
        return [.. all];
    }

    private static float[] Print(Frame frame, int row, int column, int dx, int dy)
    {
        int w = frame.Width, h = frame.Height;
        double s = h / 1000.0, size = 58 * s, step = Span / Cells;
        var corner = ScreenInventory.Corner(w, h, row, column);
        corner.Offset(dx, dy);
        var print = new float[Cells * Cells * 3];
        for (int j = 0; j < Cells; j++)
            for (int i = 0; i < Cells; i++)
            {
                int xa = (int)(corner.X + (From + i * step) * size), ya = (int)(corner.Y + (From - 0.04 + j * step) * size);
                int xb = Math.Max(xa + 1, (int)(corner.X + (From + (i + 1) * step) * size));
                int yb = Math.Max(ya + 1, (int)(corner.Y + (From - 0.04 + (j + 1) * step) * size));
                double r = 0, g = 0, b = 0;
                int n = 0;
                for (int y = Math.Max(0, ya); y < yb && y < h; y++)
                    for (int x = Math.Max(0, xa); x < xb && x < w; x++)
                    {
                        int k = y * frame.Stride + x * 4;
                        b += frame.Data[k];
                        g += frame.Data[k + 1];
                        r += frame.Data[k + 2];
                        n++;
                    }
                int at = (j * Cells + i) * 3;
                if (n > 0)
                    (print[at], print[at + 1], print[at + 2]) = ((float)(r / n), (float)(g / n), (float)(b / n));
            }
        return print;
    }

    /// <summary>An empty slot seen: its picture kept (taken from what the items are told apart by).</summary>
    public static void SeenEmpty(Frame frame, int row, int column) => _empty = Print(frame, row, column);

    /// <summary>How far apart two pictures are: 0 the same, 1 nothing alike.</summary>
    public static double Apart(float[] a, float[] b)
    {
        if (a.Length != b.Length)
            return 1;
        var empty = _empty ?? EmptyGuess;
        double diff = 0, ink = 0;
        for (int j = 0; j < Cells; j++)
            for (int i = 0; i < Cells; i++)
            {
                if (Masked(i, j))
                    continue;
                for (int ch = 0; ch < 3; ch++)
                {
                    int k = (j * Cells + i) * 3 + ch;
                    double fa = a[k] - empty[k], fb = b[k] - empty[k];
                    diff += Math.Abs(fa - fb);
                    ink += Math.Abs(fa) + Math.Abs(fb);
                }
            }
        return ink < 1e-3 ? 0 : diff / ink;
    }

    /// <summary>
    /// As <see cref="Apart"/>, only over the cells where the kept picture has the item (its background left out): a new
    /// item's glow (the game lights a fresh item's slot purple, with sparkles, till the pointer goes over it) changes the
    /// background, the item much less (the user: "itemleri parlasa da tanıması lazım").
    /// </summary>
    public static double ApartOnItem(float[] kept, float[] seen)
    {
        if (kept.Length != seen.Length)
            return 1;
        var empty = _empty ?? EmptyGuess;
        double diff = 0, ink = 0;
        int cells = 0;
        for (int j = 0; j < Cells; j++)
            for (int i = 0; i < Cells; i++)
            {
                if (Masked(i, j))
                    continue;
                int k = (j * Cells + i) * 3;
                double own = Math.Abs(kept[k] - empty[k]) + Math.Abs(kept[k + 1] - empty[k + 1]) + Math.Abs(kept[k + 2] - empty[k + 2]);
                if (own < ItemInk)
                    continue;
                cells++;
                for (int ch = 0; ch < 3; ch++)
                {
                    double fa = kept[k + ch] - empty[k + ch], fb = seen[k + ch] - empty[k + ch];
                    diff += Math.Abs(fa - fb);
                    ink += Math.Abs(fa) + Math.Abs(fb);
                }
            }
        // Too little of the item to tell it by (a small ring…): not compared so.
        return cells < MinItemCells || ink < 1e-3 ? 1 : diff / ink;
    }

    /// <summary>
    /// How much of what the slot shows the kept picture doesn't have (0: all of it there, 1: none): the slot's cells that
    /// are an item's (not empty, not the glow's purple or its white sparkles) where the kept picture is empty. A thin
    /// item's picture (a bow) fits inside many a glowing one (an axe was taken for a bow): this tells them apart.
    /// </summary>
    public static double Unexplained(float[] kept, float[] seen)
    {
        if (kept.Length != seen.Length)
            return 1;
        var empty = _empty ?? EmptyGuess;
        int shown = 0, missing = 0;
        for (int j = 0; j < Cells; j++)
            for (int i = 0; i < Cells; i++)
            {
                if (Masked(i, j))
                    continue;
                int k = (j * Cells + i) * 3;
                double r = seen[k], g = seen[k + 1], b = seen[k + 2];
                double ink = Math.Abs(r - empty[k]) + Math.Abs(g - empty[k + 1]) + Math.Abs(b - empty[k + 2]);
                if (ink < ItemInk || Glow(r, g, b))
                    continue;
                shown++;
                double own = Math.Abs(kept[k] - empty[k]) + Math.Abs(kept[k + 1] - empty[k + 1]) + Math.Abs(kept[k + 2] - empty[k + 2]);
                if (own < ItemInk / 2)
                    missing++;
            }
        return shown == 0 ? 0 : missing / (double)shown;
    }

    /// <summary>A new item's glow: purple (blue over green) or its near-white sparkles.</summary>
    private static bool Glow(double r, double g, double b) => b - g >= 22 && r >= g - 6 || r + g + b > 620;

    /// <summary>A cell is the item's when it differs from an empty slot's this much (r + g + b).</summary>
    private const double ItemInk = 60;
    private const int MinItemCells = 12;

    /// <summary>An empty slot's picture before one is seen (dark: its usual colour).</summary>
    private static readonly float[] EmptyGuess = Enumerable.Repeat(22f, Cells * Cells * 3).ToArray();
}
