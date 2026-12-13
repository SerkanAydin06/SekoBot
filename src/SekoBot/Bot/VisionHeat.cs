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
