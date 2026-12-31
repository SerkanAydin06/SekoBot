using System.Text;
using System.Text.Json;
using SekoBot.Config;

namespace SekoBot.Vision;

/// <summary>An item of a shop read from the screen: its slot (0..89), what its box said.</summary>
internal sealed record StallItem(int Slot, string Name, long Price, int Count, string Bonuses);

/// <summary>A player's shop read from the screen: its owner (as the window shows him) and items, when.</summary>
internal sealed record StallRead(string Owner, int Level, DateTime Seen, List<StallItem> Items);

/// <summary>One line of the market list: an item and the shop it is in.</summary>
internal sealed record StallListing(string Name, long Price, int Count, string Bonuses, string Owner, DateTime Seen);

/// <summary>
/// The market as read from the screen (GÖRÜNTÜ: no memory), one entry per shop owner, the newest reading replacing the
/// older one; kept in pazar\gorunum-pazar.json (and a .csv beside it to open in Excel).
/// </summary>
internal sealed class StallBook
{
    private readonly object _gate = new();
    private readonly List<StallRead> _shops = [];
    private readonly string? _file;

    public StallBook(string? file = null) => _file = file;

    public static string DefaultFile => Path.Combine(ProfileStore.Directory, "pazar", "gorunum-pazar.json");

    private static StallBook? _shared;
    private static readonly object SharedGate = new();
    /// <summary>The market read on every computer (read again when the file changed: the shared pool brought another's).</summary>
    public static StallBook Shared
    {
        get
        {
            lock (SharedGate)
            {
                if (_shared == null || _shared.FileTime() != _shared._fileTime)
                    _shared = Load(DefaultFile);
                return _shared;
            }
        }
    }

    private DateTime _fileTime;
    /// <summary>The file was there but couldn't be read: read before anything is written over it.</summary>
    private bool _unread;

    private DateTime FileTime()
    {
        try { return _file == null ? default : File.GetLastWriteTimeUtc(_file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return _fileTime; }
    }

    public int Shops { get { lock (_gate) return _shops.Count; } }
    public int Items { get { lock (_gate) return _shops.Sum(s => s.Items.Count); } }
    public StallRead? Last { get { lock (_gate) return _shops.MaxBy(s => s.Seen); } }

    /// <summary>A shop read: replaces the same owner's older reading (an unread owner: kept apart by its time).</summary>
    public void Add(StallRead shop)
    {
        lock (_gate)
        {
            if (shop.Owner.Length > 0)
                _shops.RemoveAll(s => string.Equals(s.Owner, shop.Owner, StringComparison.OrdinalIgnoreCase));
            _shops.Add(shop);
        }
        Save();
    }

    /// <summary>Every item, cheapest first; with <paramref name="text"/> only those whose name, bonuses or owner hold it.</summary>
    public List<StallListing> Find(string text = "")
    {
        string t = text.Trim();
        lock (_gate)
            return [.. _shops.SelectMany(s => s.Items.Select(i => new StallListing(i.Name, i.Price, i.Count, i.Bonuses, s.Owner, s.Seen)))
                .Where(l => t.Length == 0 || Has(l.Name, t) || Has(l.Bonuses, t) || Has(l.Owner, t))
                .OrderBy(l => l.Name, StringComparer.Create(new System.Globalization.CultureInfo("tr-TR"), true)).ThenBy(l => l.Price)];
    }

    private static bool Has(string where, string what) =>
        where.Contains(what, StringComparison.OrdinalIgnoreCase) ||
        new System.Globalization.CultureInfo("tr-TR").CompareInfo.IndexOf(where, what, System.Globalization.CompareOptions.IgnoreCase) >= 0;

    public string Csv()
    {
        var sb = new StringBuilder("Eşya;Fiyat;Adet;Efsunlar;Satıcı;Okundu\r\n");
        foreach (var l in Find())
            sb.Append(Cell(l.Name)).Append(';').Append(l.Price).Append(';').Append(l.Count).Append(';').Append(Cell(l.Bonuses)).Append(';')
                .Append(Cell(l.Owner)).Append(';').Append(l.Seen.ToString("yyyy-MM-dd HH:mm")).Append("\r\n");
        return sb.ToString();
    }

    private static string Cell(string s) => s.Contains(';') || s.Contains('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    public static StallBook Load(string file)
    {
        var book = new StallBook(file);
        book._fileTime = book.FileTime();
        try
        {
            if (File.Exists(file) && JsonSerializer.Deserialize<List<StallRead>>(Trouble.ReadPatiently(file)) is { } shops)
                book._shops.AddRange(shops.Where(s => s.Items != null));
        }
        catch (JsonException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { (book._unread, book._fileTime) = (true, default); }
        return book;
    }

    private void Save()
    {
        if (_file == null)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            if (_unread)
            {
                var kept = Load(_file);
                if (kept._unread)
                    return;
                lock (_gate)
                    _shops.AddRange(kept._shops.Where(k => !_shops.Any(s => string.Equals(s.Owner, k.Owner, StringComparison.OrdinalIgnoreCase))).ToList());
                _unread = false;
            }
            string json;
            lock (_gate)
                json = JsonSerializer.Serialize(_shops, new JsonSerializerOptions { WriteIndented = true });
            Trouble.WriteSafely(_file, json);
            _fileTime = FileTime();
            File.WriteAllText(Path.ChangeExtension(_file, ".csv"), Csv(), new UTF8Encoding(true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
