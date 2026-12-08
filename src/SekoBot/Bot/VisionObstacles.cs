using SekoBot.Config;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ: the obstacles off the roads (rocks, slopes, cliffs, trees) the user put on the live map (world units), kept
/// per map in veri\gorunum-engeller.json and shared by every PARDUS. The bot marks none itself (the user: "bot kendi
/// engel uydurmasın; ben harita üzerinden düzenleme yapabileyim": its catches were mostly mobs holding the character).
/// The game's own M map already gives the mountains (<see cref="RoadMap"/>). Nothing of it reads the game's memory.
/// </summary>
internal static class VisionObstacles
{
    internal sealed class Spot
    {
        public double X { get; set; }
        public double Y { get; set; }
        /// <summary>Kept from the bot's own catches before (read from old files; never counted now).</summary>
        public int Hits { get; set; }
        public bool Leafy { get; set; }
        /// <summary>Put on the map by the user.</summary>
        public bool Manual { get; set; }
        public DateTime Last { get; set; }
        /// <summary>An obstacle the bot keeps off: the user's.</summary>
        public bool Sure => Manual;

        /// <summary>Its shape (the user: "sadece yuvarlak değil, düz çizgi, kare alan gibi"): a circle (the old ones), a line, a rectangle.</summary>
        public ObstacleShape Shape { get; set; }
        /// <summary>A circle's radius, a line's half thickness (world units); 0: the old default (<see cref="Reach"/> / <see cref="LineHalf"/>).</summary>
        public double R { get; set; }
        /// <summary>A line's other end, a rectangle's opposite corner (world units).</summary>
        public double X2 { get; set; }
        public double Y2 { get; set; }

        /// <summary>The radius (circle) or half thickness (line) in use.</summary>
        public double Size => R > 0 ? R : Shape == ObstacleShape.Line ? LineHalf : Reach;

        /// <summary>How far (world units) a point is from the obstacle: 0 inside or on it.</summary>
        public double Distance(double x, double y)
        {
            switch (Shape)
            {
                case ObstacleShape.Line:
                    return Math.Max(0, SegmentDistance(x, y, X, Y, X2, Y2) - Size);
                case ObstacleShape.Box:
                {
                    double dx = Math.Max(Math.Max(Math.Min(X, X2) - x, 0), x - Math.Max(X, X2));
                    double dy = Math.Max(Math.Max(Math.Min(Y, Y2) - y, 0), y - Math.Max(Y, Y2));
                    return Math.Sqrt(dx * dx + dy * dy);
                }
                default:
                    return Math.Max(0, Math.Sqrt((x - X) * (x - X) + (y - Y) * (y - Y)) - Size);
            }
        }

        /// <summary>Its middle (where it grows and shrinks from).</summary>
        public (double X, double Y) Middle => Shape == ObstacleShape.Circle ? (X, Y) : ((X + X2) / 2, (Y + Y2) / 2);

        /// <summary>
        /// Points over the whole obstacle about <paramref name="step"/> apart (world units): what the bot keeps off (it
        /// knows obstacles as spots). A small circle is its middle alone.
        /// </summary>
        public List<(double X, double Y)> Fill(double step)
        {
            var points = new List<(double X, double Y)>();
            if (Shape == ObstacleShape.Circle && Size <= step)
            {
                points.Add((X, Y));
                return points;
            }
            double reach = Shape == ObstacleShape.Box ? 0 : Size;
            double left = Math.Min(X, Shape == ObstacleShape.Circle ? X : X2) - reach, right = Math.Max(X, Shape == ObstacleShape.Circle ? X : X2) + reach;
            double top = Math.Min(Y, Shape == ObstacleShape.Circle ? Y : Y2) - reach, bottom = Math.Max(Y, Shape == ObstacleShape.Circle ? Y : Y2) + reach;
            // Not too many on a big one.
            step = Math.Max(step, Math.Sqrt((right - left) * (bottom - top) / MostPoints));
            for (double y = top; y <= bottom + 0.5; y += step)
                for (double x = left; x <= right + 0.5; x += step)
                    if (Distance(x, y) <= step / 2)
                        points.Add((x, y));
            // Its spine, so a thin line has no gaps.
            if (Shape == ObstacleShape.Line)
            {
                double length = Math.Sqrt((X2 - X) * (X2 - X) + (Y2 - Y) * (Y2 - Y));
                int n = Math.Max(1, (int)Math.Ceiling(length / step));
                for (int i = 0; i <= n; i++)
                    points.Add((X + (X2 - X) * i / n, Y + (Y2 - Y) * i / n));
            }
            if (Shape == ObstacleShape.Circle)
                points.Add((X, Y));
            return points;
        }

        /// <summary>Circles covering it (the way across the map keeps off circles): a circle itself, else its points.</summary>
        public IEnumerable<(double X, double Y, double R)> Discs(double step) =>
            Shape == ObstacleShape.Circle ? [(X, Y, Size)] : Fill(step).Select(p => (p.X, p.Y, step * 0.75));

        /// <summary>The obstacle <paramref name="k"/> times as big round its middle (not smaller than a metre or two).</summary>
        public void Grow(double k)
        {
            if (Shape == ObstacleShape.Circle)
            {
                R = Math.Clamp(Size * k, MinSize, MaxSize);
                return;
            }
            var (mx, my) = Middle;
            double w = Math.Abs(X2 - X), h = Math.Abs(Y2 - Y), longest = Math.Max(w, h);
            // Kept between the smallest and the biggest (a line by its length, a box by its longer side).
            k = Math.Clamp(k, MinSize * 2 / Math.Max(1, longest), MaxSize * 2 / Math.Max(1, longest));
            (X, Y, X2, Y2) = (mx + (X - mx) * k, my + (Y - my) * k, mx + (X2 - mx) * k, my + (Y2 - my) * k);
            if (Shape == ObstacleShape.Line)
                R = Math.Clamp(Size * Math.Sqrt(k), LineHalf / 2, MaxSize / 4);
        }
    }

    /// <summary>A circle's default reach for a line (world units, 1.5 m each side).</summary>
    internal const double LineHalf = 150;
    /// <summary>The smallest obstacle (world units: a metre) and the biggest (60 m).</summary>
    internal const double MinSize = 100, MaxSize = 6000;
    /// <summary>At most this many points from one obstacle.</summary>
    private const int MostPoints = 500;
    /// <summary>A click this near an obstacle's edge (world units) finds it.</summary>
    internal const double Near = 100;

    private static double SegmentDistance(double x, double y, double ax, double ay, double bx, double by)
    {
        double dx = bx - ax, dy = by - ay, len = dx * dx + dy * dy;
        double t = len <= 0 ? 0 : Math.Clamp(((x - ax) * dx + (y - ay) * dy) / len, 0, 1);
        double px = ax + t * dx - x, py = ay + t * dy - y;
        return Math.Sqrt(px * px + py * py);
    }

    /// <summary>The user's obstacle under a point (world units), the nearest; null: none.</summary>
    internal static Spot? Under(IEnumerable<Spot> spots, double x, double y) =>
        spots.Where(s => s.Manual && s.Distance(x, y) <= Near).OrderBy(s => s.Distance(x, y)).FirstOrDefault();

    /// <summary>An obstacle's reach on the map (world units, 4 m): ways keep this far off it, a click this near takes it away.</summary>
    internal const double Reach = 400;
    /// <summary>At most this many kept a map.</summary>
    internal const int MostPerMap = 2000;

    public static string FilePath => Path.Combine(ProfileStore.Directory, "gorunum-engeller.json");

    /// <summary>Changed each time the user changes them (the bot takes them again at once).</summary>
    public static int Version => _version;
    private static volatile int _version;

    /// <summary>
    /// A click on the live map: the user's obstacle under it taken away, else one put there. True: put, false: taken.
    /// </summary>
    internal static bool Toggle(List<Spot> spots, double x, double y, DateTime at)
    {
        var near = Under(spots, x, y);
        if (near != null)
        {
            spots.Remove(near);
            return false;
        }
        spots.Add(new Spot { X = x, Y = y, Manual = true, Last = at });
        if (spots.Count > MostPerMap)
            spots.Remove(spots.OrderBy(s => s.Manual).ThenBy(s => s.Last).First());
        return true;
    }

    private static readonly object Gate = new();
    private static Dictionary<string, List<Spot>> _known = new();
    private static DateTime _readAt = DateTime.MinValue;

    /// <summary>The user's click on the live map (see <see cref="Toggle(List{Spot}, double, double, DateTime)"/>).</summary>
    public static bool Toggle(string map, double x, double y)
    {
        bool put = false;
        var all = SharedFile.Update<Dictionary<string, List<Spot>>>(FilePath, file =>
        {
            if (!file.TryGetValue(map, out var spots))
                file[map] = spots = [];
            put = Toggle(spots, x, y, DateTime.Now);
        });
        Changed(all);
        return put;
    }

    /// <summary>A shape drawn on the live map (a circle, a line, a rectangle) kept on <paramref name="map"/>.</summary>
    public static void Add(string map, Spot spot)
    {
        spot.Manual = true;
        spot.Last = DateTime.Now;
        Changed(SharedFile.Update<Dictionary<string, List<Spot>>>(FilePath, file =>
        {
            if (!file.TryGetValue(map, out var spots))
                file[map] = spots = [];
            spots.Add(spot);
            if (spots.Count > MostPerMap)
                spots.Remove(spots.OrderBy(s => s.Manual).ThenBy(s => s.Last).First());
        }));
    }

    /// <summary>The obstacle under a point made <paramref name="k"/> times as big (the mouse wheel on it); false: none there.</summary>
    public static bool Grow(string map, double x, double y, double k)
    {
        bool found = false;
        var all = SharedFile.Update<Dictionary<string, List<Spot>>>(FilePath, file =>
        {
            if (file.TryGetValue(map, out var spots) && Under(spots, x, y) is { } spot)
            {
                spot.Grow(k);
                spot.Last = DateTime.Now;
                found = true;
            }
        });
        if (found)
            Changed(all);
        return found;
    }

    /// <summary>The obstacle under a point taken away; false: none there.</summary>
    public static bool Remove(string map, double x, double y)
    {
        bool found = false;
        var all = SharedFile.Update<Dictionary<string, List<Spot>>>(FilePath, file =>
        {
            if (file.TryGetValue(map, out var spots) && Under(spots, x, y) is { } spot)
                found = spots.Remove(spot);
        });
        if (found)
            Changed(all);
        return found;
    }

    /// <summary>Every obstacle forgotten (every map).</summary>
    public static void Clear() => Changed(SharedFile.Update<Dictionary<string, List<Spot>>>(FilePath, file => file.Clear()));

    private static void Changed(Dictionary<string, List<Spot>>? all)
    {
        lock (Gate)
            (_known, _readAt) = (all ?? new(), DateTime.Now);
        _version++;
    }

    /// <summary>The bot's own catches of before (not the user's) cleared once: mostly mobs holding the character.</summary>
    private static void CleanOnce()
    {
        string done = FilePath + ".temizlendi-2";
        if (File.Exists(done))
            return;
        try
        {
            if (File.Exists(FilePath))
                SharedFile.Update<Dictionary<string, List<Spot>>>(FilePath, file =>
                {
                    foreach (var spots in file.Values)
                        spots.RemoveAll(s => !s.Manual);
                });
            File.WriteAllText(done, DateTime.Now.ToString("O"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Background.Quiet("Engel dosyası temizlenemedi", e);
        }
    }

    private static bool _cleaned;

    /// <summary>The map's obstacles (read again from the file once a minute: other PARDUS may change them too).</summary>
    public static IReadOnlyList<Spot> On(string map)
    {
        if (!_cleaned)
        {
            _cleaned = true;
            CleanOnce();
        }
        lock (Gate)
        {
            if (DateTime.Now - _readAt > TimeSpan.FromMinutes(1))
            {
                _readAt = DateTime.Now;
                try
                {
                    if (File.Exists(FilePath))
                        _known = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, List<Spot>>>(File.ReadAllText(FilePath)) ?? new();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                {
                    Background.Quiet("Engel dosyası okunamadı", e);
                }
            }
            return _known.TryGetValue(map, out var spots) ? [.. spots] : [];
        }
    }
}

/// <summary>An obstacle's shape on the live map.</summary>
internal enum ObstacleShape { Circle, Line, Box }
