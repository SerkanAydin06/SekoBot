using System.Text.Json;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: the items the bot picked up itself (read from the chat's "… Kazandın." lines), how many of each,
/// kept in a file (veri/gorunum-toplanan.json) so they are known after PARDUS is closed and opened again. Only these
/// may be thrown away (the user's own items are never touched); a thrown one is taken off.
/// </summary>
internal sealed class VisionPicked(string? path = null)
{
    private readonly string _path = path ?? Path.Combine(Config.ProfileStore.Directory, "gorunum-toplanan.json");
    private readonly object _gate = new();
    /// <summary>By the item's plain name (<see cref="VisionItems.Plain"/>): its name as read and how many.</summary>
    private Dictionary<string, Entry>? _items;

    internal sealed record Entry(string Name, int Count);

    private Dictionary<string, Entry> Items()
    {
        if (_items != null)
            return _items;
        try
        {
            if (File.Exists(_path) && JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(_path)) is { } kept)
                return _items = kept;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return _items = [];
    }

    private void Save()
    {
        try
        {
            string tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_items));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The saved item's name when it is known (the chat and the menu may be read a little differently), else the plain name.</summary>
    private static string Key(string name) => VisionItems.Plain(VisionItems.Find(name)?.Name ?? name);

    public void Add(string name, int count = 1)
    {
        string key = Key(name);
        if (key.Length < 3)
            return;
        lock (_gate)
        {
            var items = Items();
            items[key] = new Entry(items.TryGetValue(key, out var e) ? e.Name : name, (e?.Count ?? 0) + count);
            Save();
        }
    }

    /// <summary>How many of this item the bot picked up and still has (a name read a little wrong is still found).</summary>
    public int Count(string name)
    {
        string key = Key(name);
        lock (_gate)
        {
            var items = Items();
            if (items.TryGetValue(key, out var e))
                return e.Count;
            // Neither read found in the saved item data: the names compared, a letter or two may differ.
            var near = items.Where(i => Math.Abs(i.Key.Length - key.Length) <= 2 && VisionItems.Distance(i.Key, key, 2) <= 2).ToList();
            return near.Count == 1 ? near[0].Value.Count : 0;
        }
    }

    public void Thrown(string name)
    {
        string key = Key(name);
        lock (_gate)
        {
            var items = Items();
            if (!items.TryGetValue(key, out var e))
            {
                var near = items.Where(i => Math.Abs(i.Key.Length - key.Length) <= 2 && VisionItems.Distance(i.Key, key, 2) <= 2).ToList();
                if (near.Count != 1)
                    return;
                (key, e) = (near[0].Key, near[0].Value);
            }
            if (e.Count <= 1)
                items.Remove(key);
            else
                items[key] = e with { Count = e.Count - 1 };
            Save();
        }
    }
}
