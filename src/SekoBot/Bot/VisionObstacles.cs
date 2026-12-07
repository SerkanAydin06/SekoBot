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
    }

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
        var near = spots.Where(s => s.Manual && (s.X - x) * (s.X - x) + (s.Y - y) * (s.Y - y) < Reach * Reach)
            .OrderBy(s => (s.X - x) * (s.X - x) + (s.Y - y) * (s.Y - y)).FirstOrDefault();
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
