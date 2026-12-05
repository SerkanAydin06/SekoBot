using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>A small grey copy of the ground round the character, to see how far the picture slid from one to the next.</summary>
internal sealed class GroundThumb
{
    public required int Cell { get; init; }
    public required int Columns { get; init; }
    public required int Rows { get; init; }
    public required byte[] Light { get; init; }
}

/// <summary>
/// Whether the character walks, from the picture alone: the camera follows the character, so walking slides the
/// ground under it; standing (stuck at a wall too) the ground stays. Two looks a moment apart: the slide that
/// lays the one over the other best (most of the ground matching) is how far it walked. Only the ground well
/// off the game's bars, buttons and minimap, and not the character itself (it moves its arms and legs in place).
/// </summary>
internal static class ScreenMotion
{
    /// <summary>The part of the picture looked at (of the width / height).</summary>
    private const double Left = 0.14, Right = 0.84, Top = 0.08, Bottom = 0.84;

    public static GroundThumb? Thumb(Frame frame)
    {
        int w = frame.Width, h = frame.Height;
        if (w < 200 || h < 150)
            return null;
        int cell = Math.Max(4, h / 100);
        int x0 = (int)(w * Left), y0 = (int)(h * Top);
        int columns = ((int)(w * Right) - x0) / cell, rows = ((int)(h * Bottom) - y0) / cell;
        var light = new byte[columns * rows];
        var data = frame.Data;
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < columns; c++)
        {
            int sum = 0, n = 0;
            // Every other pixel of the cell is enough.
            for (int y = y0 + r * cell; y < y0 + (r + 1) * cell; y += 2)
            {
                int row = y * frame.Stride;
                for (int x = x0 + c * cell; x < x0 + (c + 1) * cell; x += 2)
                {
                    int i = row + x * 4;
                    sum += data[i] + data[i + 1] * 2 + data[i + 2];
                    n++;
                }
            }
            light[r * columns + c] = (byte)(sum / (n * 4));
        }
        return new GroundThumb { Cell = cell, Columns = columns, Rows = rows, Light = light };
    }

    /// <summary>
    /// How far (pixels) the ground slid from <paramref name="before"/> to <paramref name="after"/>; null when the
    /// two can't be laid over each other (a window opened, the map changed).
    /// </summary>
    public static double? Slide(GroundThumb before, GroundThumb after)
    {
        if (before.Columns != after.Columns || before.Rows != after.Rows || before.Cell != after.Cell)
            return null;
        int columns = before.Columns, rows = before.Rows;
        int reach = Math.Min(rows / 4, 18);
        // The character in the middle: left out (it moves in place).
        int mc0 = columns * 2 / 5, mc1 = columns * 3 / 5, mr0 = rows * 7 / 20, mr1 = rows * 13 / 20;
        double best = double.MaxValue, still = double.MaxValue, all = 0;
        int tries = 0;
        (int X, int Y) bestAt = (0, 0);
        for (int dy = -reach; dy <= reach; dy++)
        for (int dx = -reach; dx <= reach; dx++)
        {
            long diff = 0;
            int n = 0;
            for (int r = reach; r < rows - reach; r++)
            {
                bool band = r >= mr0 && r < mr1;
                int a = r * columns, b = (r + dy) * columns + dx;
                for (int c = reach; c < columns - reach; c++)
                {
                    if (band && c >= mc0 && c < mc1)
                        continue;
                    diff += Math.Abs(before.Light[a + c] - after.Light[b + c]);
                    n++;
                }
            }
            double mean = n == 0 ? double.MaxValue : (double)diff / n;
            if (dx == 0 && dy == 0)
                still = mean;
            all += mean;
            tries++;
            if (mean < best)
                (best, bestAt) = (mean, (dx, dy));
        }
        // Nothing lies over well (everything changed), or everywhere about as well (ground with nothing to tell
        // one spot from another): no answer.
        if (best > 25 || best > all / tries * 0.6)
            return null;
        // Standing: the ground matches as it is (a little noise from grass, mobs walking by).
        if (still <= best * 1.15 + 1)
            return 0;
        return Math.Sqrt(bestAt.X * bestAt.X + bestAt.Y * bestAt.Y) * before.Cell;
    }
}
