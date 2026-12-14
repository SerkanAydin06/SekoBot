using SekoBot.Config;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: where the character was on the map (world units), cell by cell (2 m): how long on the way (to the seller,
/// back to the farm area), how long farming, how many times caught there. The user (2026-12-13): "botun gittiği bulunduğu
/// alanlara ne kadar bulunduğunu göstersin … yarın ısı haritasına göre en uygun yolu çıkarırız". Kept in
/// veri\isi-haritasi.json, shared by every PARDUS (each one's news added to the file once a minute).
/// </summary>
internal sealed class VisionHeat
{
    /// <summary>One cell's side (world units: 2 m).</summary>
    internal const double CellSize = 200;
    /// <summary>One look counted at most this long (a pause between looks not counted as time there).</summary>
    internal const double MostSeconds = 1.5;

    /// <summary>One cell: seconds on the way, seconds farming, times caught.</summary>
    internal sealed class Cell
    {
        public double Trip { get; set; }
        public double Farm { get; set; }
        public int Stuck { get; set; }
    }

    internal static string FilePath => Path.Combine(ProfileStore.Directory, "isi-haritasi.json");
    public static VisionHeat Shared => _shared.Value;
    private static readonly Lazy<VisionHeat> _shared = new(() => new VisionHeat(FilePath));

    private readonly string _path;
    private readonly object _gate = new();
    /// <summary>All known (the file and this run's news).</summary>
    private Dictionary<string, Dictionary<string, Cell>> _all = [];
    /// <summary>This run's news not written yet.</summary>
    private readonly Dictionary<string, Dictionary<string, Cell>> _news = [];
    private bool _read;

    internal VisionHeat(string path) => _path = path;

    internal static string Key(double x, double y) => $"{(int)Math.Floor(x / CellSize)},{(int)Math.Floor(y / CellSize)}";

    private static Cell At(Dictionary<string, Dictionary<string, Cell>> maps, string map, string key)
    {
        if (!maps.TryGetValue(map, out var cells))
            maps[map] = cells = [];
        if (!cells.TryGetValue(key, out var cell))
            cells[key] = cell = new Cell();
        return cell;
    }

    private void ReadOnce()
    {
        if (_read)
            return;
        _read = true;
        try
        {
            if (File.Exists(_path))
                _all = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, Cell>>>(File.ReadAllText(_path)) ?? [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { _all = []; }
    }

    /// <summary>The character seen at a place this long (seconds), on the way or farming.</summary>
    public void Add(string map, double x, double y, bool trip, double seconds)
    {
        if (map.Length == 0 || seconds <= 0)
            return;
        seconds = Math.Min(seconds, MostSeconds);
        string key = Key(x, y);
        lock (_gate)
        {
            ReadOnce();
            foreach (var cell in new[] { At(_all, map, key), At(_news, map, key) })
                if (trip)
                    cell.Trip += seconds;
                else
                    cell.Farm += seconds;
        }
    }

    /// <summary>Caught at a place (walking, not getting on).</summary>
    public void Stuck(string map, double x, double y)
    {
        if (map.Length == 0)
            return;
        string key = Key(x, y);
        lock (_gate)
        {
            ReadOnce();
            At(_all, map, key).Stuck++;
            At(_news, map, key).Stuck++;
        }
    }

    /// <summary>The map's cells (their middles, world units) with what was counted there.</summary>
    public List<(double X, double Y, double Trip, double Farm, int Stuck)> Cells(string map)
    {
        lock (_gate)
        {
            ReadOnce();
            if (!_all.TryGetValue(map, out var cells))
                return [];
            var list = new List<(double, double, double, double, int)>(cells.Count);
            foreach (var (key, cell) in cells)
            {
                int comma = key.IndexOf(',');
                if (comma > 0 && int.TryParse(key[..comma], out int c) && int.TryParse(key[(comma + 1)..], out int r))
                    list.Add(((c + 0.5) * CellSize, (r + 0.5) * CellSize, cell.Trip, cell.Farm, cell.Stuck));
            }
            return list;
        }
    }

    /// <summary>Everything counted forgotten, on every map (the user: "ısı haritasını sıfırlama"): the file emptied too.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _all = [];
            _news.Clear();
            _read = true;
        }
        SharedFile.Update<Dictionary<string, Dictionary<string, Cell>>>(_path, file => file.Clear());
    }

    /// <summary>A step onto a cell never walked costs this much (a gap of a cell or two in the trail is crossed).</summary>
    internal const double UnwalkedCost = 6;
    /// <summary>Each time caught in a cell adds this much to a step there.</summary>
    internal const double StuckCost = 15;
    /// <summary>The trail must pass this near both ends (world units, 20 m) for a way along it.</summary>
    internal const double RouteReach = 2000;

    /// <summary>
    /// The way the bot itself walked before (the heat map, the user: "ısı haritasından kendi bulsun"): through the cells it
    /// was in on the way (the more often the cheaper), round the ones it got caught in, a cell or two across a gap at
    /// most. From the walked cell nearest <paramref name="from"/> to the one nearest <paramref name="to"/> (within
    /// <paramref name="endReach"/>). Its corners (the goal last); null: no such trail.
    /// </summary>
    /// <param name="blocked">Never walked through (the mountains, the water, the user's obstacles), whatever the heat map says.</param>
    public List<(double X, double Y)>? Route(string map, (double X, double Y) from, (double X, double Y) to, double endReach,
        Func<double, double, bool>? blocked = null)
    {
        var cells = new Dictionary<(int C, int R), (double Time, int Stuck)>();
        var shut = new Dictionary<(int C, int R), bool>();
        bool Shut((int C, int R) k)
        {
            if (blocked == null)
                return false;
            if (!shut.TryGetValue(k, out bool s))
                shut[k] = s = blocked((k.C + 0.5) * CellSize, (k.R + 0.5) * CellSize);
            return s;
        }
        foreach (var c in Cells(map))
            if (c.Trip + c.Farm > 0)
                cells[((int)Math.Floor(c.X / CellSize), (int)Math.Floor(c.Y / CellSize))] = (c.Trip + c.Farm, c.Stuck);
        if (cells.Count == 0)
            return null;
        (double X, double Y) Mid((int C, int R) k) => ((k.C + 0.5) * CellSize, (k.R + 0.5) * CellSize);
        double Far((double X, double Y) a, (double X, double Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
        (int C, int R)? NearestWalked((double X, double Y) p, double reach)
        {
            (int C, int R)? best = null;
            double most = reach;
            foreach (var (k, v) in cells)
                if (v.Stuck == 0 && Far(Mid(k), p) is var d && d < most && !Shut(k))
                    (best, most) = (k, d);
            return best;
        }
        if (NearestWalked(from, RouteReach) is not { } start || NearestWalked(to, Math.Max(RouteReach, endReach)) is not { } goal)
            return null;
        double most = Math.Max(1, cells.Values.Max(v => v.Time));
        double Cost((int C, int R) k)
        {
            // Caught next to it: a railing, a tree there (a third as dear as caught in it).
            int beside = 0;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if ((dx != 0 || dy != 0) && cells.TryGetValue((k.C + dx, k.R + dy), out var n))
                        beside += n.Stuck;
            if (!cells.TryGetValue(k, out var v))
                return UnwalkedCost + beside * StuckCost / 3;
            // Walked a lot: about 1; once: about 2.
            return 2 - Math.Log(1 + v.Time) / Math.Log(1 + most) + v.Stuck * StuckCost + beside * StuckCost / 3;
        }
        bool Near((int C, int R) k)
        {
            if (cells.ContainsKey(k))
                return true;
            // Off the trail only next to it (a gap of a cell or two).
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    if (cells.ContainsKey((k.C + dx, k.R + dy)))
                        return true;
            return false;
        }
        var cost = new Dictionary<(int C, int R), double> { [start] = 0 };
        var came = new Dictionary<(int C, int R), (int C, int R)>();
        var open = new PriorityQueue<(int C, int R), double>();
        double Guess((int C, int R) k) => Math.Sqrt(Math.Pow(k.C - goal.C, 2) + Math.Pow(k.R - goal.R, 2));
        open.Enqueue(start, Guess(start));
        bool found = false;
        int steps = 0;
        while (open.TryDequeue(out var k, out double pri) && steps++ < 400_000)
        {
            if (k == goal)
            {
                found = true;
                break;
            }
            if (pri - Guess(k) > cost[k] + 1e-6)
                continue;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0)
                        continue;
                    var n = (k.C + dx, k.R + dy);
                    if (!Near(n) || Shut(n))
                        continue;
                    double c = cost[k] + (dx != 0 && dy != 0 ? 1.4142 : 1) * Cost(n);
                    if (!cost.TryGetValue(n, out double was) || c < was)
                    {
                        cost[n] = c;
                        came[n] = k;
                        open.Enqueue(n, c + Guess(n));
                    }
                }
        }
        if (!found)
            return null;
        var path = new List<(double X, double Y)>();
        for (var k = goal; ; k = came[k])
        {
            path.Add(Mid(k));
            if (k == start)
                break;
        }
        path.Reverse();
        var corners = VisionRoutes.Thin(path, 80);
        if (corners.Count > 0 && Far(corners[0], from) < 150)
            corners.RemoveAt(0);
        if (corners.Count == 0 || Far(corners[^1], to) > 50)
            corners.Add(to);
        else
            corners[^1] = to;
        return corners;
    }

    /// <summary>This run's news added to the file (another PARDUS's news kept); what everyone knows read back.</summary>
    public void Save()
    {
        Dictionary<string, Dictionary<string, Cell>> news;
        lock (_gate)
        {
            if (_news.Count == 0)
                return;
            news = _news.ToDictionary(m => m.Key, m => m.Value.ToDictionary(c => c.Key, c => new Cell { Trip = c.Value.Trip, Farm = c.Value.Farm, Stuck = c.Value.Stuck }));
            _news.Clear();
        }
        var written = SharedFile.Update<Dictionary<string, Dictionary<string, Cell>>>(_path, file =>
        {
            foreach (var (map, cells) in news)
                foreach (var (key, cell) in cells)
                {
                    var into = At(file, map, key);
                    into.Trip = Math.Round(into.Trip + cell.Trip, 1);
                    into.Farm = Math.Round(into.Farm + cell.Farm, 1);
                    into.Stuck += cell.Stuck;
                }
        });
        lock (_gate)
        {
            if (written == null)
            {
                // Not reached: kept for the next time.
                foreach (var (map, cells) in news)
                    foreach (var (key, cell) in cells)
                    {
                        var back = At(_news, map, key);
                        back.Trip += cell.Trip;
                        back.Farm += cell.Farm;
                        back.Stuck += cell.Stuck;
                    }
                return;
            }
            // What everyone knows, with the news of this run since.
            _all = written;
            foreach (var (map, cells) in _news)
                foreach (var (key, cell) in cells)
                {
                    var into = At(_all, map, key);
                    into.Trip += cell.Trip;
                    into.Farm += cell.Farm;
                    into.Stuck += cell.Stuck;
                }
            _read = true;
        }
    }
}
