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

    private DateTime _fileTime;

    private DateTime FileTime()
    {
        try { return File.GetLastWriteTimeUtc(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return _fileTime; }
    }

    /// <summary>The entries, read again when the file changed (the shared pool brought another computer's).</summary>
    private List<Entry> Entries()
    {
        if (_entries != null && FileTime() == _fileTime)
            return _entries;
        _entries = [];
        _unread = false;
        try
        {
            _fileTime = FileTime();
            if (File.Exists(path))
                _entries = JsonSerializer.Deserialize<List<Entry>>(Config.Trouble.ReadPatiently(path)) ?? [];
        }
        catch (JsonException) { }
        // Read again at the next look, and not written over until then.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { (_unread, _fileTime) = (true, default); }
        return _entries;
    }

    private bool _unread;

    private void Write(List<Entry> all)
    {
        if (_unread)
            return;
        Config.Trouble.WriteSafely(path, JsonSerializer.Serialize(all));
        _fileTime = FileTime();
    }

    public int Count { get { lock (_gate) return Entries().Count; } }

    /// <summary>How far a kept picture is from a slot's (its prints a pixel off each way: the nearest counts).</summary>
    private static double Apart(float[] kept, float[][] prints) => prints.Min(p => ScreenItemIcon.Apart(kept, p));

    /// <summary>
    /// Not known as a whole: compared again on the item alone (a new item glowing: its background lit), surer than the
    /// whole picture must be: near and nothing else near (<see cref="ScreenItemIcon.ApartOnItem"/>).
    /// </summary>
    private string? FindOnItem(float[][] prints)
    {
        string? best = null;
        double bestApart = double.MaxValue, otherApart = double.MaxValue;
        foreach (var e in Entries())
        {
            double d = prints.Min(p => ScreenItemIcon.ApartOnItem(e.Print, p));
            // Much of the slot not in the kept picture: another item (a thin one's picture fits inside it).
            if (d <= OnItemAlike + 0.1 && prints.Min(p => ScreenItemIcon.Unexplained(e.Print, p)) > MostUnexplained)
                continue;
            if (d < bestApart)
            {
                if (best != null && best != e.Name)
                    otherApart = bestApart;
                (best, bestApart) = (e.Name, d);
            }
            else if (e.Name != best && d < otherApart)
                otherApart = d;
        }
        return bestApart <= OnItemAlike && otherApart > bestApart + 0.08 ? best : null;
    }

    /// <summary>The item alone this far apart at most (the glow tints it a little).</summary>
    internal const double OnItemAlike = 0.15;

    /// <summary>At most this much of a glowing slot's item may be missing from the kept picture (measured: the same
    /// item 0 – 0.30, a bow's picture in an axe's, a sword's, an armour's slot 0.35 – 0.62).</summary>
    internal const double MostUnexplained = 0.32;

    /// <summary>The item this picture shows (its name without "+N"; null: not known, or two names alike).</summary>
    public string? Find(float[] print) => Find([print]);

    /// <summary>The item a slot shows by its prints (<see cref="ScreenItemIcon.Prints"/>).</summary>
    public string? Find(float[][] prints) => Find(prints, out _);

    /// <summary>As <see cref="Find(float[][])"/>; <paramref name="glowing"/>: known only by the item without its
    /// background (a new item's glow over the slot): less sure.</summary>
    public string? Find(float[][] prints, out bool glowing)
    {
        glowing = false;
        lock (_gate)
        {
            string? best = null;
            double bestApart = double.MaxValue, otherApart = double.MaxValue;
            foreach (var e in Entries())
            {
                double d = Apart(e.Print, prints);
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
            if (bestApart <= ScreenItemIcon.Alike && otherApart > bestApart + 0.04)
                return best;
            glowing = true;
            return FindOnItem(prints);
        }
    }

    // ---- The pictures themselves (the side panel shows a picked-up item at once, as the game draws it) ----
    private (float[] Print, Bitmap Picture)? _glimpse;
    private readonly Dictionary<string, Bitmap?> _pictures = [];
    /// <summary>A name read once with a picture: kept when read again with the same one.</summary>
    private readonly Dictionary<string, float[]> _waiting = [];
    /// <summary>A name read with a slot's print, not learnt yet: learnt when read again with the same picture (seen: an
    /// armour's name read with a green potion's picture once; the potion was then taken for the armour).</summary>
    private Dictionary<string, List<float[]>>? _onceRead;
    /// <summary>The first reads kept in a file too (the user: "10 eşya var ama sadece 1 için resminden tanınıyor": each
    /// update restarted PARDUS and the first reads were lost; the second read never came in the same run).</summary>
    private Dictionary<string, List<float[]>> _once
    {
        get
        {
            if (_onceRead != null)
                return _onceRead;
            _onceRead = [];
            try
            {
                if (File.Exists(OnceFile))
                    _onceRead = JsonSerializer.Deserialize<Dictionary<string, List<float[]>>>(File.ReadAllText(OnceFile)) ?? [];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
            return _onceRead;
        }
    }

    private string OnceFile => Path.ChangeExtension(path, null) + "-bekleyen.json";

    private void SaveOnce()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Config.Trouble.WriteSafely(OnceFile, JsonSerializer.Serialize(_once));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
    /// <summary>A picture kept (its name): told in the log.</summary>
    public Action<string>? Kept { get; set; }
    private string PictureFolder => Path.Combine(Path.GetDirectoryName(path)!, "gorunum-esya-gorselleri");
    private string PictureFile(string key) => Path.Combine(PictureFolder, VisionItems.Plain(key) + ".png");

    /// <summary>
    /// A slot's print just taken: its picture cut with it (two slots high: a tall item's lower half too), kept with the
    /// name if <see cref="Learn"/> is told it for this print.
    /// </summary>
    public void Glimpse(float[] print, Capture.Frame frame, int row, int column)
    {
        int size = (int)Math.Round(58 * frame.Height / 1000.0);
        var corner = ScreenInventory.Corner(frame.Width, frame.Height, row, column);
        int high = row + 1 < ScreenInventory.Rows ? 2 * size : size;
        if (BotEngine.Cut(frame, new Rectangle(corner.X, corner.Y, size, high)) is { } picture)
            lock (_gate)
                _glimpse = (print, picture);
    }

    /// <summary>An item's picture as kept (null: none yet). Shared: not to be disposed.</summary>
    public Bitmap? Picture(string name)
    {
        string key = Base(name);
        lock (_gate)
        {
            if (_pictures.TryGetValue(key, out var known))
                return known;
            Bitmap? read = null;
            try
            {
                if (File.Exists(PictureFile(key)))
                    using (var file = new Bitmap(PictureFile(key)))
                        read = new Bitmap(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
            return _pictures[key] = read;
        }
    }

    /// <summary>The glimpse of this print kept as the item's picture (one slot high unless the item is tall).</summary>
    private void KeepPicture(string key, string name, float[][] prints)
    {
        var print = prints[0];
        if (_glimpse is not { } g || !ReferenceEquals(g.Print, print))
            return;
        _glimpse = null;
        if (_pictures.TryGetValue(key, out var had) && had != null || File.Exists(PictureFile(key)))
            return;
        // Kept only when the name is read a second time with the same picture (seen: one name read with another
        // slot's picture: a necklace kept with an armour's picture). The first one waits.
        if (!_waiting.TryGetValue(key, out var first) || Apart(first, prints) > ScreenItemIcon.Alike)
        {
            _waiting[key] = print;
            return;
        }
        _waiting.Remove(key);
        bool tall = (VisionItems.Find(name) ?? VisionItems.Find(key + "+0")) is { } info && SekoBot.Memory.CharacterProgress.TwoSlots(info.Vnum);
        var picture = g.Picture;
        if (!tall && picture.Height > picture.Width * 3 / 2)
            picture = picture.Clone(new Rectangle(0, 0, picture.Width, picture.Width), picture.PixelFormat); // the slot square
        _pictures[key] = picture;
        try
        {
            Directory.CreateDirectory(PictureFolder);
            picture.Save(PictureFile(key), System.Drawing.Imaging.ImageFormat.Png);
            Kept?.Invoke(key);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException) { }
    }

    /// <summary>What has been learnt, for the user to check (the user: "hangi eşyaları kaydetmiş doğru mu diye
    /// bakıcam"): every name known by its picture (how many pictures of it are kept) and every name with a picture for
    /// the side panel. A picture's file is named by the plain name: its real name is the learnt one, else
    /// <paramref name="nameOf"/>'s (the item data's), else the plain one.</summary>
    public List<(string Name, int Prints, bool Picture, bool Waiting)> Learnt(Func<string, string?>? nameOf = null)
    {
        lock (_gate)
        {
            var list = Entries().GroupBy(e => e.Name).Select(g => (Name: g.Key, Prints: g.Count(), Picture: File.Exists(PictureFile(g.Key)), Waiting: false)).ToList();
            var named = list.Select(l => VisionItems.Plain(l.Name)).ToHashSet();
            // Read once only: learnt the next time its name is read with the same picture.
            foreach (var (name, reads) in _once)
                if (reads.Count > 0 && named.Add(VisionItems.Plain(name)))
                    list.Add((name, 0, File.Exists(PictureFile(name)), true));
            try
            {
                if (Directory.Exists(PictureFolder))
                    foreach (string file in Directory.GetFiles(PictureFolder, "*.png"))
                    {
                        string plain = Path.GetFileNameWithoutExtension(file);
                        if (named.Add(plain))
                            list.Add((nameOf?.Invoke(plain) ?? plain, 0, true, false));
                    }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return [.. list.OrderBy(l => l.Name, StringComparer.CurrentCulture)];
        }
    }

    /// <summary>An item learnt wrong forgotten (the user's "sil"): its prints, its picture file and what waits for a
    /// second read; it is learnt again the next times its name is read (true: something was forgotten).</summary>
    public bool Forget(string name)
    {
        string plain = VisionItems.Plain(Base(name));
        lock (_gate)
        {
            var all = Entries();
            int dropped = all.RemoveAll(e => VisionItems.Plain(e.Name) == plain);
            foreach (var k in _once.Keys.Where(k => VisionItems.Plain(k) == plain).ToList())
                _once.Remove(k);
            SaveOnce();
            foreach (var k in _waiting.Keys.Where(k => VisionItems.Plain(k) == plain).ToList())
                _waiting.Remove(k);
            foreach (var k in _pictures.Keys.Where(k => VisionItems.Plain(k) == plain).ToList())
                _pictures.Remove(k); // not disposed: the side panel may still draw it
            bool removed = false;
            try
            {
                string picture = Path.Combine(PictureFolder, plain + ".png");
                if (File.Exists(picture))
                {
                    File.Delete(picture);
                    removed = true;
                }
                if (dropped > 0)
                    Write(all);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return dropped > 0 || removed;
        }
    }

    /// <summary>
    /// Taught by the user (a slot pointed at, its name picked, the picture confirmed): learnt at once, no second read
    /// waited for; another name with the same picture forgotten; the picture kept for the side panel (replacing one).
    /// </summary>
    public void Teach(string name, float[][] prints, Bitmap picture)
    {
        string key = Base(name);
        if (key.Length == 0 || prints.Length == 0)
            return;
        lock (_gate)
        {
            var all = Entries();
            all.RemoveAll(e => Apart(e.Print, prints) <= ScreenItemIcon.Alike / 2);
            all.Add(new Entry(key, prints[0]));
            if (all.Count > Most)
                all.RemoveAt(0);
            _once.Remove(key);
            _waiting.Remove(key);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                Write(all);
                SaveOnce();
                Directory.CreateDirectory(PictureFolder);
                var copy = new Bitmap(picture);
                copy.Save(PictureFile(key), System.Drawing.Imaging.ImageFormat.Png);
                _pictures[key] = copy;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException) { }
        }
    }

    /// <summary>An item's name read with its slot's picture: kept (true: new).</summary>
    public bool Learn(string name, float[] print) => Learn(name, [print]);

    /// <summary>
    /// An item's name read with its slot's prints (<see cref="ScreenItemIcon.Prints"/>; the first is kept): learnt the
    /// second time the same name is read with the same picture (true: new).
    /// </summary>
    public bool Learn(string name, float[][] prints)
    {
        string key = Base(name);
        if (key.Length < 3 || prints.Length == 0)
            return false;
        var print = prints[0];
        lock (_gate)
            KeepPicture(key, name, prints);
        lock (_gate)
        {
            var all = Entries();
            // Already known so (the same name this alike): not kept twice.
            if (all.Any(e => e.Name == key && Apart(e.Print, prints) <= ScreenItemIcon.Alike / 2))
                return false;
            // Read once only: waits for a second read with the same picture.
            if (!_once.TryGetValue(key, out var seen))
                _once[key] = seen = [];
            if (!seen.Any(p => Apart(p, prints) <= ScreenItemIcon.Alike))
            {
                seen.Add(print);
                if (seen.Count > 4)
                    seen.RemoveAt(0);
                SaveOnce();
                return false;
            }
            _once.Remove(key);
            SaveOnce();
            // Another name with the same picture: that one was read wrong or both look alike: the old one dropped.
            all.RemoveAll(e => e.Name != key && Apart(e.Print, prints) <= ScreenItemIcon.Alike / 2);
            all.Add(new Entry(key, print));
            if (all.Count > Most)
                all.RemoveAt(0);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                Write(all);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return true;
        }
    }
}
