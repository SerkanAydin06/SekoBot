using System.Text.Json;
using SekoBot.Bot;
using SekoBot.Config;

namespace SekoBot.Vision;

/// <summary>
/// The pictures of the names on the ground the text reader read (<see cref="GroundPrint"/>), kept in a file by the
/// screen's height: a name seen again is known by its picture at once. A picture is trusted once read to the same name
/// twice some time apart (a misread name not learnt); one alike two names' pictures isn't known by it. Measured on
/// 300 game screens (2026-12-14): the same name's picture alike 98 % of the time, two names' never; 456 of 639 names
/// known by the picture, none wrong, 13 the reader could not read ("Amija+0" read "Amip+0") known.
/// </summary>
internal sealed class GroundNameBook
{
    internal sealed class Entry
    {
        public string Name { get; set; } = "";
        public int Width { get; set; }
        public int Height { get; set; }
        public string Bits { get; set; } = "";
        /// <summary>How many times the text reader read this picture to this name.</summary>
        public int Seen { get; set; }
        public DateTime At { get; set; }
        [System.Text.Json.Serialization.JsonIgnore]
        public GroundPrint? Print { get; set; }
    }

    internal static string FilePath => Path.Combine(ProfileStore.Directory, "gorunum-yer-adlari.json");
    public static GroundNameBook Shared => _shared.Value;
    private static readonly Lazy<GroundNameBook> _shared = new(() => new GroundNameBook(FilePath));

    /// <summary>Alike enough to be the same name: at most this share of the pixels differing, and at most this many in
    /// a letter's width (one digit of the upgrade apart is more).</summary>
    internal const double SameShare = 0.10;
    internal const int SameLetterMost = 12;
    /// <summary>Read to the same name this many times: trusted.</summary>
    internal const int TrustedAfter = 2;
    /// <summary>Read to the same name again at least this long after: counted again.</summary>
    internal static readonly TimeSpan TrustApart = TimeSpan.FromSeconds(20);
    /// <summary>Pictures kept of one name at most (the writing over a lighter or a darker ground), of all at most.</summary>
    private const int PerName = 8, Most = 1500;

    private readonly string? _path;
    private readonly object _gate = new();
    private Dictionary<string, List<Entry>> _all = [];
    private bool _read, _changed;
    private DateTime _savedAt = DateTime.MinValue;

    internal GroundNameBook(string? path) => _path = path;

    private static string Key(int screenHeight) => screenHeight.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private void ReadOnce()
    {
        if (_read)
            return;
        _read = true;
        if (_path == null || !File.Exists(_path))
            return;
        try
        {
            _all = JsonSerializer.Deserialize<Dictionary<string, List<Entry>>>(File.ReadAllText(_path)) ?? [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { _all = []; }
        foreach (var e in _all.Values.SelectMany(l => l))
            e.Print = GroundPrint.FromBits(e.Width, e.Height, e.Bits);
    }

    /// <summary>The trusted pictures known of names at this screen height.</summary>
    public int Count(int screenHeight)
    {
        lock (_gate)
        {
            ReadOnce();
            return _all.TryGetValue(Key(screenHeight), out var list) ? list.Count(e => e.Seen >= TrustedAfter) : 0;
        }
    }

    /// <summary>The name a picture is of (null: not known, or alike two names).</summary>
    public string? Know(int screenHeight, GroundPrint print)
    {
        lock (_gate)
        {
            ReadOnce();
            if (!_all.TryGetValue(Key(screenHeight), out var list))
                return null;
            string? name = null;
            double best = double.MaxValue;
            foreach (var e in list)
            {
                if (e.Print is not { } p || Alike(p, print) is not { } share)
                    continue;
                if (e.Seen < TrustedAfter)
                    continue;
                if (name != null && name != e.Name)
                    return null;
                if (share < best)
                    (name, best) = (e.Name, share);
            }
            return name;
        }
    }

    /// <summary>The name a picture with part of it hidden is of (a mob's or an owner's name over it): the one trusted
    /// name whose whole picture it is a part of (null: none, or more than one).</summary>
    public string? KnowCovered(int screenHeight, GroundPrint print)
    {
        lock (_gate)
        {
            ReadOnce();
            if (!_all.TryGetValue(Key(screenHeight), out var list))
                return null;
            string? name = null;
            foreach (var e in list)
            {
                if (e.Seen < TrustedAfter || e.Print is not { } whole || e.Name == name || print.PartOf(whole) == null)
                    continue;
                if (name != null)
                    return null;
                name = e.Name;
            }
            return name;
        }
    }

    /// <summary>How unlike two pictures are when alike enough to be the same name (null: not).</summary>
    internal static double? Alike(GroundPrint a, GroundPrint b) =>
        a.Unlike(b) is { } u && u.Share <= SameShare && u.Letter <= SameLetterMost ? u.Share : null;

    /// <summary>A picture the text reader read to a name: learnt (trusted once read so twice).</summary>
    public void Learn(int screenHeight, GroundPrint print, string name, DateTime? when = null)
    {
        var at = when ?? DateTime.Now;
        if (name.Length == 0)
            return;
        lock (_gate)
        {
            ReadOnce();
            string key = Key(screenHeight);
            if (!_all.TryGetValue(key, out var list))
                _all[key] = list = [];
            Entry? same = null;
            double best = double.MaxValue;
            foreach (var e in list)
                if (e.Print is { } p && e.Name == name && Alike(p, print) is { } share && share < best)
                    (same, best) = (e, share);
            // Counted again only some time after (the same label read twice a moment apart, a mob over it the same way
            // both times, is one reading).
            if (same != null)
            {
                if (at - same.At >= TrustApart)
                {
                    same.Seen++;
                    same.At = at;
                    _changed |= same.Seen == TrustedAfter || same.Seen % 10 == 0;
                }
                return;
            }
            var mine = list.Where(e => e.Name == name).ToList();
            if (mine.Count >= PerName)
                list.Remove(mine.OrderBy(e => e.Seen).ThenBy(e => e.At).First());
            if (list.Count >= Most)
                list.Remove(list.OrderBy(e => e.Seen).ThenBy(e => e.At).First());
            list.Add(new Entry { Name = name, Width = print.Width, Height = print.Height, Bits = print.Bits(), Seen = 1, At = at, Print = print });
            _changed = true;
        }
    }

    /// <summary>What was learnt written to the file (now and then; every PARDUS on the computer adds its own).</summary>
    public void SaveNow(bool force = false)
    {
        Dictionary<string, List<Entry>> mine;
        lock (_gate)
        {
            if (_path == null || !_changed || !force && DateTime.Now - _savedAt < TimeSpan.FromMinutes(1))
                return;
            (_changed, _savedAt) = (false, DateTime.Now);
            mine = _all.ToDictionary(k => k.Key, k => k.Value.ToList());
        }
        var written = SharedFile.Update<Dictionary<string, List<Entry>>>(_path, file =>
        {
            foreach (var (key, list) in mine)
            {
                if (!file.TryGetValue(key, out var there))
                    file[key] = there = [];
                foreach (var e in list)
                {
                    var same = there.FirstOrDefault(t => t.Name == e.Name && t.Width == e.Width && t.Height == e.Height && t.Bits == e.Bits);
                    if (same == null)
                        there.Add(e);
                    else
                        (same.Seen, same.At) = (Math.Max(same.Seen, e.Seen), same.At > e.At ? same.At : e.At);
                }
                // Kept small: the most read pictures of each name.
                var kept = there.GroupBy(t => t.Name).SelectMany(g => g.OrderByDescending(t => t.Seen).ThenByDescending(t => t.At).Take(PerName))
                    .OrderByDescending(t => t.Seen).ThenByDescending(t => t.At).Take(Most).ToList();
                there.Clear();
                there.AddRange(kept);
            }
        });
        if (written == null)
            return;
        lock (_gate)
        {
            _all = written;
            foreach (var e in _all.Values.SelectMany(l => l))
                e.Print ??= GroundPrint.FromBits(e.Width, e.Height, e.Bits);
        }
    }
}
