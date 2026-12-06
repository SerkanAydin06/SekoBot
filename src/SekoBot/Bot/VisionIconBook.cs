using System.Text.Json;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: the items' pictures learnt (the user: "tüm itemleri resminden tanıması, envanteri açınca ise hemen ne
/// olduğunu görmesi lazım"). Each time an item's name is read in the bag (its menu, the seller's question) its slot's
/// picture is kept with the name (without its "+N": the picture is the same for every upgrade), in a file: from then
/// on the item is known by its picture at once, nothing clicked. Thread-safe.
/// </summary>
internal sealed class VisionIconBook(string path)
{
    private sealed record Entry(string Name, float[] Print);
    private List<Entry>? _entries;
    private readonly object _gate = new();
    private const int Most = 600;

    /// <summary>The name without the upgrade at its end ("Deri Ayakkabı+2" → "Deri Ayakkabı").</summary>
    public static string Base(string name)
    {
        int i = name.LastIndexOf('+');
        return (i > 0 ? name[..i] : name).Trim();
    }

    private List<Entry> Entries()
    {
        if (_entries != null)
            return _entries;
        _entries = [];
        try
        {
            if (File.Exists(path))
                _entries = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(path)) ?? [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return _entries;
    }

    public int Count { get { lock (_gate) return Entries().Count; } }

    /// <summary>The item this picture shows (its name without "+N"; null: not known, or two names alike).</summary>
    public string? Find(float[] print)
    {
        lock (_gate)
        {
            string? best = null;
            double bestApart = double.MaxValue, otherApart = double.MaxValue;
            foreach (var e in Entries())
            {
                double d = ScreenItemIcon.Apart(e.Print, print);
                if (d < bestApart)
                {
                    if (best != null && best != e.Name)
                        otherApart = bestApart;
                    (best, bestApart) = (e.Name, d);
                }
                else if (e.Name != best && d < otherApart)
                    otherApart = d;
            }
            // Sure only when nothing else is nearly as alike.
            return bestApart <= ScreenItemIcon.Alike && otherApart > bestApart + 0.04 ? best : null;
        }
    }

    /// <summary>An item's name read with its slot's picture: kept (true: new).</summary>
    public bool Learn(string name, float[] print)
    {
        string key = Base(name);
        if (key.Length < 3)
            return false;
        lock (_gate)
        {
            var all = Entries();
            // Already known so (the same name this alike): not kept twice.
            if (all.Any(e => e.Name == key && ScreenItemIcon.Apart(e.Print, print) <= ScreenItemIcon.Alike / 2))
                return false;
            // Another name with the same picture: that one was read wrong or both look alike: the old one dropped.
            all.RemoveAll(e => e.Name != key && ScreenItemIcon.Apart(e.Print, print) <= ScreenItemIcon.Alike / 2);
            all.Add(new Entry(key, print));
            if (all.Count > Most)
                all.RemoveAt(0);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, JsonSerializer.Serialize(all));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return true;
        }
    }
}
