using SekoBot.Config;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: ways the user taught (the user, 2026-12-14: "bot belli ki kendi bulamayacak yolu … hem oyuncu kendi
/// yürüyerek öğretebilsin hem haritadan çizebilsin"): walked once by hand (the place followed on the M map and the little
/// map) or drawn on the live map. Each is a line of points on a map (world units); a trip walks along the one that passes
/// near where the character is and ends near where it goes, either way. Kept in veri\gorunum-rotalar.json (every PARDUS,
/// the shared pool too).
/// </summary>
internal static class VisionRoutes
{
    internal sealed class Route
    {
        public string Name { get; set; } = "";
        /// <summary>How it was made: "yürüyerek" or "çizim".</summary>
        public string How { get; set; } = "";
        public DateTime At { get; set; }
        /// <summary>Its points, [x, y] (world units).</summary>
        public List<double[]> Points { get; set; } = [];

        internal IEnumerable<(double X, double Y)> Line => Points.Where(p => p.Length >= 2).Select(p => (p[0], p[1]));
    }

    public static string FilePath => Path.Combine(ProfileStore.Directory, "gorunum-rotalar.json");

    private static readonly object Gate = new();
    private static Dictionary<string, List<Route>>? _read;
    private static DateTime _readTime;
    private static int _version;

    /// <summary>Changes each time the routes change (the live map draws them again, the planned way is found again).</summary>
    public static int Version => _version;

    /// <summary>The routes kept on a map (the file read again when another PARDUS or the pool changed it).</summary>
    public static IReadOnlyList<Route> On(string map)
    {
        lock (Gate)
        {
            var all = ReadNow();
            return all.TryGetValue(map, out var list) ? [.. list] : [];
        }
    }

    private static Dictionary<string, List<Route>> ReadNow()
    {
        DateTime time;
        try { time = File.Exists(FilePath) ? File.GetLastWriteTimeUtc(FilePath) : DateTime.MinValue; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { time = _readTime; }
        if (_read != null && time == _readTime)
            return _read;
        try
        {
            _read = File.Exists(FilePath)
                ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, List<Route>>>(File.ReadAllText(FilePath)) ?? []
                : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { _read ??= []; }
        _readTime = time;
        _version++;
        return _read;
    }

    private static void Changed(Dictionary<string, List<Route>>? written)
    {
        lock (Gate)
        {
            if (written != null)
            {
                _read = written;
                try { _readTime = File.GetLastWriteTimeUtc(FilePath); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            _version++;
        }
    }

    /// <summary>A route kept on a map (its points thinned: a corner where the line turns).</summary>
    public static Route Add(string map, IReadOnlyList<(double X, double Y)> points, string how)
    {
        var thin = Thin(points, 80);
        var route = new Route
        {
            How = how,
            At = DateTime.Now,
            Name = (how == "çizim" ? "Çizilen rota" : "Yürünen rota") + " · " + DateTime.Now.ToString("dd.MM HH:mm"),
            Points = [.. thin.Select(p => new[] { Math.Round(p.X), Math.Round(p.Y) })],
        };
        Changed(SharedFile.Update<Dictionary<string, List<Route>>>(FilePath, all =>
        {
            if (!all.TryGetValue(map, out var list))
                all[map] = list = [];
            list.Add(route);
        }));
        return route;
    }

    /// <summary>The route passing nearest a point (within <paramref name="reach"/> world units) taken away (true: one was).</summary>
    public static bool RemoveNear(string map, double x, double y, double reach)
    {
        bool removed = false;
        var written = SharedFile.Update<Dictionary<string, List<Route>>>(FilePath, all =>
        {
            if (!all.TryGetValue(map, out var list))
                return;
            int best = -1;
            double most = reach;
            for (int i = 0; i < list.Count; i++)
                if (DistanceTo([.. list[i].Line], x, y) is var d && d < most)
                    (best, most) = (i, d);
            if (best < 0)
                return;
            list.RemoveAt(best);
            removed = true;
        });
        if (removed)
            Changed(written);
        return removed;
    }

    /// <summary>Every route of a map taken away.</summary>
    public static void Clear(string map) =>
        Changed(SharedFile.Update<Dictionary<string, List<Route>>>(FilePath, all => all.Remove(map)));

    /// <summary>How far a point is from a line of points (world units; MaxValue: no line).</summary>
    internal static double DistanceTo(IReadOnlyList<(double X, double Y)> line, double x, double y)
    {
        double best = double.MaxValue;
        for (int i = 0; i < line.Count; i++)
        {
            var a = line[i];
            var b = i + 1 < line.Count ? line[i + 1] : a;
            double dx = b.X - a.X, dy = b.Y - a.Y, len = dx * dx + dy * dy;
            double t = len <= 0 ? 0 : Math.Clamp(((x - a.X) * dx + (y - a.Y) * dy) / len, 0, 1);
            double px = a.X + dx * t - x, py = a.Y + dy * t - y;
            best = Math.Min(best, Math.Sqrt(px * px + py * py));
        }
        return best;
    }

    /// <summary>A line's corners only: points dropped while the line stays within <paramref name="within"/> of them
    /// (Douglas–Peucker).</summary>
    internal static List<(double X, double Y)> Thin(IReadOnlyList<(double X, double Y)> points, double within)
    {
        if (points.Count <= 2)
            return [.. points];
        var keep = new bool[points.Count];
        keep[0] = keep[^1] = true;
        var stack = new Stack<(int A, int B)>();
        stack.Push((0, points.Count - 1));
        while (stack.Count > 0)
        {
            var (a, b) = stack.Pop();
            int far = -1;
            double most = within;
            for (int i = a + 1; i < b; i++)
                if (DistanceTo([points[a], points[b]], points[i].X, points[i].Y) is var d && d > most)
                    (far, most) = (i, d);
            if (far < 0)
                continue;
            keep[far] = true;
            stack.Push((a, far));
            stack.Push((far, b));
        }
        return [.. points.Where((_, i) => keep[i])];
    }

    /// <summary>The length of a line (world units).</summary>
    internal static double Length(IReadOnlyList<(double X, double Y)> line)
    {
        double sum = 0;
        for (int i = 1; i < line.Count; i++)
            sum += Math.Sqrt(Math.Pow(line[i].X - line[i - 1].X, 2) + Math.Pow(line[i].Y - line[i - 1].Y, 2));
        return sum;
    }

    /// <summary>A route joined this far from the character at most (world units, 150 m; the way onto it round the
    /// mountains). 40 m before: from the west bridge (~50 m off) the taught route wasn't taken at all (2026-12-14).</summary>
    internal const double JoinReach = 15000;

    /// <summary>
    /// The way from <paramref name="from"/> to <paramref name="to"/> along a taught route: the route passing within
    /// <see cref="JoinReach"/> of the start and within <paramref name="endReach"/> of the goal, walked from its point nearest
    /// the start to its point nearest the goal (either way along it); the shortest such if several. Its corners (the goal
    /// last) and the route's name; null: none fits.
    /// </summary>
    internal static (List<(double X, double Y)> Corners, string Name)? WayAlong(IEnumerable<Route> routes,
        (double X, double Y) from, (double X, double Y) to, double endReach)
    {
        (List<(double X, double Y)> Corners, string Name)? best = null;
        double bestLength = double.MaxValue;
        foreach (var route in routes)
        {
            var line = Dense([.. route.Line], 100);
            if (line.Count < 2)
                continue;
            int i = Nearest(line, from), j = Nearest(line, to);
            double din = Far(line[i], from), dout = Far(line[j], to);
            if (din > JoinReach || dout > endReach || i == j)
                continue;
            var part = i < j ? line.GetRange(i, j - i + 1) : Enumerable.Range(j, i - j + 1).Select(k => line[k]).Reverse().ToList();
            double length = din + Length(part) + dout;
            if (length >= bestLength)
                continue;
            bestLength = length;
            var corners = Thin(part, 60);
            if (dout > 50)
                corners.Add(to);
            else
                corners[^1] = to;
            best = (corners, route.Name);
        }
        return best;
    }

    private static double Far((double X, double Y) a, (double X, double Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    private static int Nearest(List<(double X, double Y)> line, (double X, double Y) p)
    {
        int best = 0;
        for (int k = 1; k < line.Count; k++)
            if (Far(line[k], p) < Far(line[best], p))
                best = k;
        return best;
    }

    /// <summary>A line with a point at least every <paramref name="step"/> (world units).</summary>
    internal static List<(double X, double Y)> Dense(IReadOnlyList<(double X, double Y)> line, double step)
    {
        var dense = new List<(double X, double Y)>();
        for (int k = 0; k < line.Count; k++)
        {
            if (k > 0)
            {
                var a = line[k - 1];
                var b = line[k];
                int n = (int)Math.Ceiling(Far(a, b) / step);
                for (int s = 1; s < n; s++)
                    dense.Add((a.X + (b.X - a.X) * s / n, a.Y + (b.Y - a.Y) * s / n));
            }
            dense.Add(line[k]);
        }
        return dense;
    }
}
