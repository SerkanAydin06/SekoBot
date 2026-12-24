using System.Text.Json;

namespace SekoBot.Bot;

/// <summary>Something that happened at a place of a map.</summary>
internal sealed class MapEvent
{
    internal enum Kinds { Stuck, Item, Death }

    public Kinds Kind { get; set; }
    public DateTime At { get; set; }
    public string Map { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>The item, or what the death came from.</summary>
    public string Text { get; set; } = "";
    /// <summary>An item: not got. Null for the others.</summary>
    public bool? Missed { get; set; }
    /// <summary>How often (stuck at the same place again).</summary>
    public int Times { get; set; } = 1;
}

/// <summary>
/// Where in the last day the character died, where its dear and event items lay and where it got stuck, for the live map's
/// "Olaylar" (BELLEK). Kept on this computer (veri\harita-olaylari.json). Only looks on: no way is chosen by it.
/// </summary>
internal sealed class MapEvents
{
    internal const int KeepHours = 24, Most = 600;
    /// <summary>The same obstacle within this (world units); told again within a minute: the same time.</summary>
    internal const double SamePlace = 300;
    internal static readonly TimeSpan SameTime = TimeSpan.FromMinutes(1), SameItem = TimeSpan.FromMinutes(7);

    private readonly List<MapEvent> _all = [];
    private readonly object _gate = new();
    private readonly string? _path;

    /// <param name="path">Its file; null: kept in memory only (tests).</param>
    public MapEvents(string? path = null)
    {
        _path = path;
        if (path == null || !File.Exists(path))
            return;
        try { _all = JsonSerializer.Deserialize<List<MapEvent>>(File.ReadAllText(path)) ?? []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
    }

    private static readonly Lazy<MapEvents> One = new(() => new(Path.Combine(Config.ProfileStore.Directory, "harita-olaylari.json")));
    public static MapEvents Shared => One.Value;

    /// <summary>Goes up with every event (the map groups them again then).</summary>
    public int Version { get; private set; }

    public void Died(string map, double x, double y, string why, DateTime now) => Add(new() { Kind = MapEvent.Kinds.Death, Map = map, X = x, Y = y, Text = why, At = now });
    public void Item(string map, double x, double y, string name, bool missed, DateTime now) => Add(new() { Kind = MapEvent.Kinds.Item, Map = map, X = x, Y = y, Text = name, Missed = missed, At = now });
    public void Stuck(string map, double x, double y, DateTime now) => Add(new() { Kind = MapEvent.Kinds.Stuck, Map = map, X = x, Y = y, At = now });

    private void Add(MapEvent e)
    {
        if (e.Map.Length == 0)
            return;
        lock (_gate)
        {
            if (!Put(_all, e))
                return;
            Version++;
        }
        if (_path is { } path)
            Background.Forget(Task.Run(() => SharedFile.Update<List<MapEvent>>(path, all => Put(all, e))), "Harita olayları kaydı");
    }

    /// <returns>Whether anything changed.</returns>
    internal static bool Put(List<MapEvent> all, MapEvent e)
    {
        bool Near(MapEvent o) => o.Kind == e.Kind && o.Map == e.Map && Math.Pow(o.X - e.X, 2) + Math.Pow(o.Y - e.Y, 2) <= SamePlace * SamePlace;
        if (e.Kind == MapEvent.Kinds.Stuck && all.FindLast(Near) is { } before)
        {
            bool again = e.At - before.At >= SameTime;
            before.At = e.At;
            if (again)
                before.Times++;
            return again;
        }
        // Left lying, then got after all (or the other way round): the last word counts.
        if (e.Kind == MapEvent.Kinds.Item && all.FindLast(o => Near(o) && o.Text == e.Text && o.Missed != e.Missed && e.At - o.At < SameItem) is { } same)
        {
            (same.Missed, same.At) = (e.Missed, e.At);
            return true;
        }
        // A copy: the file's list is written while the shown one goes on changing.
        all.Add(new() { Kind = e.Kind, At = e.At, Map = e.Map, X = Math.Round(e.X), Y = Math.Round(e.Y), Text = e.Text, Missed = e.Missed });
        all.RemoveAll(o => o.At < e.At.AddHours(-KeepHours));
        if (all.Count > Most)
            all.RemoveRange(0, all.Count - Most);
        return true;
    }

    /// <summary>The map's events of the last day, the newest first.</summary>
    public List<MapEvent> On(string map, DateTime now)
    {
        lock (_gate)
            return [.. _all.Where(e => e.Map == map && e.At >= now.AddHours(-KeepHours)).OrderByDescending(e => e.At)
                .Select(e => new MapEvent { Kind = e.Kind, At = e.At, Map = e.Map, X = e.X, Y = e.Y, Text = e.Text, Missed = e.Missed, Times = e.Times })];
    }

    /// <summary>Events of a kind lying closer than <paramref name="reach"/> together (world units), the newest first in each.</summary>
    internal static List<List<MapEvent>> Groups(IEnumerable<MapEvent> events, double reach)
    {
        var groups = new List<List<MapEvent>>();
        foreach (var e in events)
            if (groups.Find(g => g[0].Kind == e.Kind && Math.Pow(g[0].X - e.X, 2) + Math.Pow(g[0].Y - e.Y, 2) <= reach * reach) is { } near)
                near.Add(e);
            else
                groups.Add([e]);
        return groups;
    }
}
