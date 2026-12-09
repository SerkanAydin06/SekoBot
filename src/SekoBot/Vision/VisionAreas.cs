namespace SekoBot.Vision;

/// <summary>
/// The farm areas kept by name (the user, 2026-12-09: "bir alanı kaydettik ona isim vererek birden fazla alan
/// kaydedebilelim … kaydettiğimiz o alanı seçip nerde olursak olalım bot o alana gidip farma başlamalı"). Each area:
/// its little map's marks (<c>NAME.bin</c>) and its middle's place on the M map (<c>NAME.json</c>) in the "alanlar"
/// folder; the one chosen named in <c>secili.txt</c>. A name chosen with no files yet: recorded where the bot is next.
/// A kept area is never made anew elsewhere: not known on the little map, the bot walks there.
/// </summary>
internal static class VisionAreas
{
    private static readonly object Gate = new();
    private static string? _folder;
    private static string? _selected;

    /// <summary>The first area's name (the one area kept before is moved in under it).</summary>
    internal const string FirstName = "Alan 1";

    /// <summary>Where the areas are kept (tests: a folder of their own).</summary>
    internal static string Folder
    {
        get { lock (Gate) return _folder ??= Path.Combine(Config.ProfileStore.Directory, "alanlar"); }
        set { lock (Gate) { _folder = value; _selected = null; } }
    }

    private static string SelectedFile => Path.Combine(Folder, "secili.txt");

    public static string BinPath(string name) => Path.Combine(Folder, name + ".bin");
    public static string PlacePath(string name) => Path.Combine(Folder, name + ".json");

    /// <summary>Whether the area was recorded (its little map kept).</summary>
    public static bool Recorded(string name) => File.Exists(BinPath(name));

    /// <summary>The area chosen now.</summary>
    public static string Selected
    {
        get
        {
            lock (Gate)
            {
                if (_selected != null)
                    return _selected;
                Migrate();
                string? read = null;
                try
                {
                    if (File.Exists(SelectedFile))
                        read = Clean(File.ReadAllText(SelectedFile));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                return _selected = read ?? Names().FirstOrDefault() ?? FirstName;
            }
        }
    }

    /// <summary>The areas kept (and the one chosen, recorded or not), by name.</summary>
    public static List<string> Names()
    {
        lock (Gate)
        {
            var names = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
            try
            {
                if (Directory.Exists(Folder))
                    foreach (var file in Directory.GetFiles(Folder))
                        if (Path.GetExtension(file) is ".bin" or ".json")
                            names.Add(Path.GetFileNameWithoutExtension(file));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (_selected != null)
                names.Add(_selected);
            return [.. names];
        }
    }

    /// <summary>An area chosen (a new name: recorded where the bot is next).</summary>
    public static void Select(string name)
    {
        string clean = Clean(name) ?? throw new ArgumentException("Alan adı boş olamaz.", nameof(name));
        lock (Gate)
        {
            Migrate();
            _selected = clean;
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(SelectedFile, clean);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>An area's files taken away; the one chosen: another chosen (none left: a new first one).</summary>
    public static void Delete(string name)
    {
        lock (Gate)
        {
            foreach (var path in new[] { BinPath(name), PlacePath(name) })
                try { File.Delete(path); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (string.Equals(_selected ?? Selected, name, StringComparison.CurrentCultureIgnoreCase))
            {
                _selected = null;
                var rest = Names();
                Select(rest.FirstOrDefault() ?? FirstName);
            }
        }
    }

    /// <summary>A name fit for a file: trimmed, the characters a file name can't hold left out; null: nothing left.</summary>
    public static string? Clean(string? name)
    {
        if (name == null)
            return null;
        var bad = Path.GetInvalidFileNameChars();
        string clean = new string(name.Where(c => !bad.Contains(c)).ToArray()).Trim().TrimEnd('.');
        if (clean.Length > 40)
            clean = clean[..40].Trim();
        return clean.Length == 0 || string.Equals(clean, "secili", StringComparison.OrdinalIgnoreCase) ? null : clean;
    }

    /// <summary>The one area kept before (beside the settings) moved in as the first area.</summary>
    private static void Migrate()
    {
        try
        {
            if (Directory.Exists(Folder))
                return;
            Directory.CreateDirectory(Folder);
            string root = Path.GetDirectoryName(Folder)!;
            string oldBin = Path.Combine(root, "gorunum-alan.bin"), oldPlace = Path.Combine(root, "gorunum-alan-yeri.json");
            if (File.Exists(oldBin))
                File.Move(oldBin, BinPath(FirstName), overwrite: true);
            if (File.Exists(oldPlace))
                File.Move(oldPlace, PlacePath(FirstName), overwrite: true);
            File.WriteAllText(SelectedFile, FirstName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
