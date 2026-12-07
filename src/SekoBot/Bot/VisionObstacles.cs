using SekoBot.Config;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ: the obstacles off the roads the bot ran into (rocks, slopes, cliffs, trees), put on the map itself (world
/// units) by the M map / the farm area's place, kept per map in veri\gorunum-engeller.json and shared by every PARDUS
/// (the user: "yolların dışındaki dağları, büyük engelleri, uçurum gibi çıkılmaz yerleri haritasına işlememiz lazım").
/// The game's own M map already gives the mountains (<see cref="RoadMap"/>); these are what it doesn't show. Nothing of
/// it reads the game's memory.
/// <para>
/// One catch alone may have been mobs holding the character: a spot counts as an obstacle once caught there twice, or
/// once in the leaves (a tree, seen on the screen).
/// </para>
/// </summary>
internal static class VisionObstacles
{
    internal sealed class Spot
    {
        public double X { get; set; }
        public double Y { get; set; }
        public int Hits { get; set; }
        public bool Leafy { get; set; }
        public DateTime Last { get; set; }
        public bool Sure => Leafy || Hits >= 2;
    }

    /// <summary>Two catches this near (world units, 4 m) are the same obstacle.</summary>
    internal const double Same = 400;
    /// <summary>An obstacle's reach on the map (world units, 4 m): ways keep this far off it.</summary>
    internal const double Reach = 400;
    /// <summary>At most this many kept a map (the oldest unsure ones go first).</summary>
    internal const int MostPerMap = 2000;

    public static string FilePath => Path.Combine(ProfileStore.Directory, "gorunum-engeller.json");

    /// <summary>A catch added to a map's list: the same spot counted again (its place averaged), else a new one.</summary>
    internal static void Add(List<Spot> spots, double x, double y, bool leafy, DateTime at)
    {
        var near = spots.Where(s => (s.X - x) * (s.X - x) + (s.Y - y) * (s.Y - y) < Same * Same)
            .OrderBy(s => (s.X - x) * (s.X - x) + (s.Y - y) * (s.Y - y)).FirstOrDefault();
        if (near != null)
        {
            near.X = (near.X * near.Hits + x) / (near.Hits + 1);
            near.Y = (near.Y * near.Hits + y) / (near.Hits + 1);
            near.Hits++;
            near.Leafy |= leafy;
            near.Last = at;
            return;
        }
        spots.Add(new Spot { X = x, Y = y, Hits = 1, Leafy = leafy, Last = at });
        if (spots.Count > MostPerMap)
            spots.Remove(spots.OrderBy(s => s.Sure).ThenBy(s => s.Last).First());
    }

    private static readonly object Gate = new();
    private static Dictionary<string, List<Spot>> _known = new();
    private static DateTime _readAt = DateTime.MinValue;

    /// <summary>A catch kept (on another thread: the file is shared).</summary>
    public static void Caught(string map, double x, double y, bool leafy)
    {
        if (map.Length == 0)
            return;
        var now = DateTime.Now;
        Background.Forget(Task.Run(() =>
        {
            var all = SharedFile.Update<Dictionary<string, List<Spot>>>(FilePath, file =>
            {
                if (!file.TryGetValue(map, out var spots))
                    file[map] = spots = [];
                Add(spots, x, y, leafy, now);
            });
            if (all != null)
                lock (Gate)
                    (_known, _readAt) = (all, DateTime.Now);
        }), "Engel kaydı");
    }

    /// <summary>Every obstacle forgotten (the user: the ones marked by mobs holding the character cleared), or only
    /// those not seen in the leaves (<paramref name="keepLeafy"/>: the trees stay).</summary>
    public static void Clear(bool keepLeafy = false)
    {
        var all = SharedFile.Update<Dictionary<string, List<Spot>>>(FilePath, file =>
        {
            foreach (var spots in file.Values)
                spots.RemoveAll(s => !keepLeafy || !s.Leafy);
        });
        lock (Gate)
            (_known, _readAt) = (all ?? new(), DateTime.Now);
    }

    /// <summary>The spots kept before mobs were told apart well (caught by a mob crowd, or with the game not in front)
    /// cleared once; the trees (leaves seen) kept.</summary>
    private static void CleanOnce()
    {
        string done = FilePath + ".temizlendi-1";
        if (File.Exists(done))
            return;
        try
        {
            if (File.Exists(FilePath))
                Clear(keepLeafy: true);
            File.WriteAllText(done, DateTime.Now.ToString("O"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Background.Quiet("Engel dosyası temizlenemedi", e);
        }
    }

    private static bool _cleaned;

    /// <summary>The map's obstacles (read again from the file once a minute: other PARDUS learn too).</summary>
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
