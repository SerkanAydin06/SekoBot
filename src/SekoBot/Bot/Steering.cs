namespace SekoBot.Bot;

/// <summary>Something in the way, seen from the character (world units, screen axes: x right, y down).</summary>
/// <param name="Hard">Closer than this it is run into.</param>
/// <param name="Soft">Passed at least this far away where there is room.</param>
/// <param name="Weight">What going through its soft ring is worth avoiding (world units of extra way).</param>
internal readonly record struct SteerBody(double X, double Y, double Hard, double Soft, double Weight);

/// <summary>
/// Which of the eight walking directions (W/A/S/D) to take to a point with bodies (mobs, players, trees) in between.
/// Every direction is tried for a few lengths and then straight on to the goal: the shortest way that runs into
/// nobody wins, turning away from the direction walked now costs a little and turning back a lot. (Before, every
/// mob beside the way pushed the direction sideways: several together pushed the character backwards, and the
/// next moment forwards again — walking to and fro on the spot; pushes from both sides made it stop.)
/// </summary>
internal static class Steering
{
    /// <summary>Bodies further than this (world units, 9 m) don't matter yet: they move on before we come.</summary>
    internal const double Look = 900;
    private static readonly double[] Lengths = [70, 150, 260, 400, 560];
    /// <summary>The cost of turning by 0, 45, 90, 135, 180 degrees (world units).</summary>
    private static readonly double[] Turn = [0, 12, 40, 110, 200];
    /// <summary>What running into somebody costs at least, and at most on top (straight through its middle).</summary>
    private const double Hit = 220, Through = 380;

    /// <summary>The direction's unit vector: 0 = right, 1 = right and down, 2 = down … 7 = right and up.</summary>
    internal static (double X, double Y) Unit(int direction) =>
        (Math.Cos(direction * Math.PI / 4), Math.Sin(direction * Math.PI / 4));

    /// <summary>How many eighths apart two directions are (0–4).</summary>
    internal static int Apart(int a, int b)
    {
        int d = Math.Abs(a - b) % 8;
        return Math.Min(d, 8 - d);
    }

    /// <param name="held">The direction walked now (-1: standing).</param>
    /// <param name="blocked">The direction that got us nowhere a moment ago (-1: none).</param>
    /// <param name="clear">Whether the ground is free from the character to a point (walls); null: not known.</param>
    internal static int Pick(double goalX, double goalY, IReadOnlyList<SteerBody> bodies, int held = -1, int blocked = -1,
        Func<double, double, bool>? clear = null)
    {
        double far = Math.Sqrt(goalX * goalX + goalY * goalY);
        // Only the part of a long way that is near: what stands further on is looked at when we get there.
        double scale = far > Look ? Look / far : 1;
        double gx = goalX * scale, gy = goalY * scale;
        far *= scale;
        var tries = new List<(double Cost, int Direction, double X, double Y)>(8 * Lengths.Length);
        for (int d = 0; d < 8; d++)
        {
            var (ux, uy) = Unit(d);
            double fixedCost = (held >= 0 ? Turn[Apart(d, held)] : 0)
                               + (blocked < 0 ? 0 : Apart(d, blocked) switch { 0 => 900, 1 => 350, _ => 0 });
            foreach (double length in Lengths)
            {
                // Not past the goal (the first length always, or a goal close by would have no way at all).
                if (length > Lengths[0] && length > far)
                    break;
                double step = Math.Min(length, Math.Max(far, 20)), x = ux * step, y = uy * step;
                double cost = fixedCost + step + Math.Sqrt((gx - x) * (gx - x) + (gy - y) * (gy - y))
                              + Cost(0, 0, x, y, gx, gy, bodies) + Cost(x, y, gx, gy, gx, gy, bodies);
                tries.Add((cost, d, x, y));
            }
        }
        tries.Sort((a, b) => a.Cost.CompareTo(b.Cost));
        if (clear != null)
            foreach (var t in tries.Take(12))
                if (clear(t.X, t.Y))
                    return t.Direction;
        return tries[0].Direction;
    }

    /// <summary>What walking from a to b past the bodies costs.</summary>
    private static double Cost(double ax, double ay, double bx, double by, double gx, double gy, IReadOnlyList<SteerBody> bodies)
    {
        double sum = 0, dx = bx - ax, dy = by - ay, long2 = dx * dx + dy * dy;
        if (long2 < 1)
            return 0;
        foreach (var c in bodies)
        {
            double t = ((c.X - ax) * dx + (c.Y - ay) * dy) / long2;
            if (t <= 0)
                continue; // walking away from it
            t = Math.Min(t, 1);
            double nx = ax + dx * t - c.X, ny = ay + dy * t - c.Y, near = Math.Sqrt(nx * nx + ny * ny);
            // The goal itself lies by it (an item at a player's feet): only a way closer to it than the goal is counts,
            // so it is come to from the free side.
            double goal = Math.Sqrt((gx - c.X) * (gx - c.X) + (gy - c.Y) * (gy - c.Y)) - 3;
            double hard = Math.Min(c.Hard, goal), soft = Math.Min(c.Soft, goal);
            double sure = 1 - 0.4 * Math.Min(1, Math.Sqrt(c.X * c.X + c.Y * c.Y) / Look); // far ones may have moved by then
            if (near < hard)
                sum += (Hit + Through * (1 - near / hard)) * sure;
            else if (near < soft)
                sum += c.Weight * (1 - (near - c.Hard) / Math.Max(1, c.Soft - c.Hard)) * sure;
        }
        return sum;
    }
}
