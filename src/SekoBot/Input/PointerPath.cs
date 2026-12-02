using SekoBot.Native;

namespace SekoBot.Input;

internal static class PointerPath
{
    internal static volatile bool Enabled;

    internal static IEnumerable<Point> Between(Point start, Point end, Random random)
    {
        double dx = (double)end.X - start.X, dy = (double)end.Y - start.Y;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        if (distance > 4)
        {
            int steps = Math.Clamp((int)Math.Ceiling(Math.Sqrt(distance)), 3, 32);
            double bend = distance < 20 ? 0 : (random.NextDouble() * 2 - 1) * Math.Min(36, distance * 0.10);
            var previous = start;
            for (int i = 1; i < steps; i++)
            {
                double t = (double)i / steps;
                double u = t * t * (3 - 2 * t);
                double offset = 4 * u * (1 - u) * bend / distance;
                var p = new Point((int)Math.Round(start.X + dx * u - dy * offset),
                    (int)Math.Round(start.Y + dy * u + dx * offset));
                if (p == previous || p == end) continue;
                yield return p;
                previous = p;
            }
        }
        yield return end;
    }

    internal static IEnumerable<Point> FromCursor(Point target)
    {
        if (!Win32.GetCursorPos(out var cursor))
            throw new InvalidOperationException("İmlecin başlangıç konumu okunamadı.");
        return Between(new Point(cursor.X, cursor.Y), target, Random.Shared);
    }
}
