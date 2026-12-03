using SekoBot.Native;

namespace SekoBot.Input;

internal static class PointerPath
{
    internal static IEnumerable<Point> Between(Point start, Point end, Random random)
    {
        double dx = (double)end.X - start.X, dy = (double)end.Y - start.Y;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        if (distance > 4)
        {
            int steps = Math.Clamp((int)Math.Ceiling(Math.Sqrt(distance) * (0.8 + 0.4 * random.NextDouble())), 3, 32);
            double width = Math.Min(36, distance * 0.10);
            double bend = random.Next(2) == 0 ? -width : width;
            double firstBend = bend * (0.4 + 0.6 * random.NextDouble());
            double lastBend = bend * (0.4 + 0.6 * random.NextDouble());
            double pace = 0.85 + 0.30 * random.NextDouble();
            var previous = start;
            for (int i = 1; i < steps; i++)
            {
                double t = (double)i / steps;
                t = Math.Pow(t, pace);
                double u = t * t * (3 - 2 * t);
                // Cubic lateral displacement goes to zero at both endpoints.
                double offset = 3 * u * (1 - u) * ((1 - u) * firstBend + u * lastBend) / distance;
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
