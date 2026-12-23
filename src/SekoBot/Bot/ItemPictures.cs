using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// The items' pictures, collected while shops are read (user 2026-12-23): esya-resimleri\ad.png, shared in the pool. Memory
/// says which item lies in which slot, so a picture's name is never guessed. Kept only when seen twice the same (in two
/// slots or at two readings): what lies over a slot for a moment is no item. A stack's picture (its number taken out) is
/// kept as "ad~.png" until a single piece, which has no number, gives a cleaner one.
/// </summary>
internal sealed class ItemPictures(string folder)
{
    public const string FolderName = "esya-resimleri";
    private const string OfStack = "~";
    /// <summary>A picture this much larger (a bigger game window) takes an old one's place.</summary>
    private const double Larger = 1.3;

    /// <summary>New files a minute at most: each goes to the pool on its own, from every computer (GitHub slows down a flood).</summary>
    internal const int MostAMinute = 10;

    private readonly object _gate = new();
    private readonly Queue<DateTime> _written = new();
    private readonly Dictionary<string, ItemPicture> _waiting = [];
    private readonly Dictionary<string, int> _heights = [];

    /// <summary>The file name of an item (one for all its levels); empty: no name to keep it by.</summary>
    public static string FileOf(string name)
    {
        string plain = VisionItems.Plain(BonusBook.BaseName(name));
        // A book tells its skill after a colon: one picture for them all.
        int colon = plain.IndexOf(':');
        if (colon > 0)
            plain = plain[..colon];
        return plain.Length is 0 or > 80 || plain.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || plain.EndsWith('~') ? "" : plain;
    }

    /// <summary>The kept picture of an item: a single piece's, else a stack's; null: none.</summary>
    public static string? Find(string folder, string name)
    {
        string plain = FileOf(name);
        if (plain.Length == 0)
            return null;
        return new[] { plain, plain + OfStack }.Select(f => Path.Combine(folder, f + ".png")).FirstOrDefault(File.Exists);
    }

    /// <summary>A picture of the item (one piece, or a stack) is still wanted, for slots of this size.</summary>
    public bool Wants(string name, bool stack, int slot)
    {
        string plain = FileOf(name);
        if (plain.Length == 0)
            return false;
        lock (_gate)
        {
            int kept = HeightOf(plain);
            if (stack)
                return kept == 0 && HeightOf(plain + OfStack) == 0;
            // An item fills most of its slot: only a much larger slot can give a much larger picture.
            return kept == 0 || slot * 0.6 > kept * Larger;
        }
    }

    private int HeightOf(string file)
    {
        if (_heights.TryGetValue(file, out int height) && height > 0)
            return height;
        try
        {
            string path = Path.Combine(folder, file + ".png");
            if (!File.Exists(path))
                return 0;
            using var stream = new MemoryStream(File.ReadAllBytes(path));
            using var picture = Image.FromStream(stream, false, false);
            return _heights[file] = picture.Height;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>A picture cut out of a slot: kept when it is the same as the one before. True: a new file written.</summary>
    public bool Take(string name, bool stack, ItemPicture picture)
    {
        string plain = FileOf(name);
        if (plain.Length == 0)
            return false;
        string file = stack ? plain + OfStack : plain;
        lock (_gate)
        {
            if (!_waiting.TryGetValue(file, out var before) || !before.Same(picture))
            {
                _waiting[file] = picture;
                return false;
            }
            while (_written.TryPeek(out var first) && DateTime.UtcNow - first > TimeSpan.FromMinutes(1))
                _written.Dequeue();
            if (_written.Count >= MostAMinute)
                return false; // the next time it is seen
            _waiting.Remove(file);
            int kept = HeightOf(file);
            if (kept > 0 && picture.Height < kept * Larger)
                return false;
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, file + ".png");
            File.WriteAllBytes(path + ".tmp", picture.Png());
            File.Move(path + ".tmp", path, overwrite: true);
            _heights[file] = picture.Height;
            _written.Enqueue(DateTime.UtcNow);
            return true;
        }
    }
}
