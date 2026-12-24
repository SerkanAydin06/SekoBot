using System.Text.Json;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>What a character picked up on a day (thrown away again: not counted), by item number.</summary>
internal sealed record DayGot(DateTime Day, Dictionary<int, int> Items);

/// <summary>
/// The items a bot got today, for "Analiz → Özet": counted here over every run and restart of the day (veri\gunun-esyalari.json),
/// told to the computer that shows every bot, which keeps the days (tum-gunlukler\NAME.esyalar.json).
/// </summary>
internal sealed class DayItems
{
    public const string FileEnd = ".esyalar.json";
    internal const int KeepDays = 60;

    private readonly object _gate = new();
    private readonly string? _path;
    private string _who = "";
    private DateTime _day;
    private Dictionary<int, int> _items = [];
    private bool _changed;
    private DateTime _savedAt;

    /// <param name="path">Its file; null: kept in memory only (tests).</param>
    public DayItems(string? path = null) => _path = path;

    public static string FilePath => Path.Combine(Config.ProfileStore.Directory, "gunun-esyalari.json");

    /// <summary>Potions are bought, not found.</summary>
    internal static bool Counts(int vnum) => vnum > 1 && Loot.KindOf(vnum) != LootKind.Potion;

    /// <param name="count">Below nothing: thrown away.</param>
    public void Note(string who, int vnum, int count, DateTime now)
    {
        if (who.Length == 0 || count == 0 || !Counts(vnum))
            return;
        lock (_gate)
        {
            Be(who, now);
            int all = _items.GetValueOrDefault(vnum) + count;
            if (all > 0)
                _items[vnum] = all;
            else
                _items.Remove(vnum);
            _changed = true;
        }
        Save(now);
    }

    /// <summary>The character's count of today: another character's or another day's is put away first.</summary>
    private void Be(string who, DateTime now)
    {
        if (who == _who && now.Date == _day)
            return;
        Write();
        (_who, _day, _items) = (who, now.Date, []);
        if (_path != null && Read(_path).GetValueOrDefault(who) is { } kept && kept.Day == now.Date)
            _items = new(kept.Items);
    }

    /// <summary>Today's so far; null: nothing yet.</summary>
    public DayGot? Today(string who, DateTime now)
    {
        if (who.Length == 0)
            return null;
        lock (_gate)
        {
            Be(who, now);
            return _items.Count > 0 ? new(_day, new(_items)) : null;
        }
    }

    /// <summary>Written twice a minute at most (or now).</summary>
    public void Save(DateTime now, bool force = false)
    {
        lock (_gate)
            if (_changed && (force || now - _savedAt >= TimeSpan.FromSeconds(30)))
            {
                _savedAt = now;
                Write();
            }
    }

    private void Write()
    {
        if (!_changed || _path == null || _who.Length == 0)
            return;
        var (who, mine) = (_who, new DayGot(_day, new(_items)));
        SharedFile.Update<Dictionary<string, DayGot>>(_path, all => all[who] = mine);
        _changed = false;
    }

    private static Dictionary<string, DayGot> Read(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, DayGot>>(File.ReadAllText(path)) ?? [] : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    // ── The computer that keeps the days ──

    /// <summary>A bot told its day so far.</summary>
    public static void Took(string folder, string name, DayGot got)
    {
        string path = Path.Combine(folder, name + FileEnd), day = got.Day.ToString("yyyy-MM-dd");
        var all = Load(path);
        if (all.TryGetValue(day, out var had) && had.Count == got.Items.Count && had.All(h => got.Items.GetValueOrDefault(h.Key) == h.Value))
            return;
        all[day] = got.Items;
        string oldest = got.Day.AddDays(-KeepDays).ToString("yyyy-MM-dd");
        foreach (string old in all.Keys.Where(d => string.CompareOrdinal(d, oldest) < 0).ToList())
            all.Remove(old);
        Config.Trouble.WriteSafely(path, JsonSerializer.Serialize(all));
    }

    internal static Dictionary<string, Dictionary<int, int>> Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, Dictionary<int, int>>>(File.ReadAllText(path)) ?? [] : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    /// <summary>Every character's days.</summary>
    public static Dictionary<string, Dictionary<string, Dictionary<int, int>>> All(string folder) => !Directory.Exists(folder) ? []
        : Directory.EnumerateFiles(folder, "*" + FileEnd).ToDictionary(f => Path.GetFileName(f)[..^FileEnd.Length], Load, StringComparer.OrdinalIgnoreCase);

    /// <summary>One character's items of the days from <paramref name="from"/> to before <paramref name="to"/>, added up.</summary>
    internal static Dictionary<int, int> Within(Dictionary<string, Dictionary<int, int>>? days, DateTime from, DateTime to)
    {
        var sum = new Dictionary<int, int>();
        foreach (var (day, items) in days ?? [])
            if (DateTime.TryParseExact(day, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var at) && at >= from.Date && at < to)
                foreach (var (vnum, count) in items)
                    sum[vnum] = sum.GetValueOrDefault(vnum) + count;
        return sum;
    }
}
