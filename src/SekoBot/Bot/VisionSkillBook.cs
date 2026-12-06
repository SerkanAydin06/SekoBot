using SekoBot.Config;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: the skills known by their picture in the skill bar (gorunum-skiller.json, shared by the SekoBots):
/// once a skill is learned to be a buff or an attack, it isn't pressed again to find out on the next start (the user:
/// "resminden tanı"). Only pictures, never memory.
/// </summary>
internal sealed class VisionSkillBook
{
    internal sealed class Entry
    {
        public byte[] Icon { get; set; } = [];
        public string Kind { get; set; } = "";
    }

    /// <summary>Two pictures this alike (correlation) are the same skill.</summary>
    internal const double Alike = 0.9;

    private readonly object _gate = new();
    private List<Entry> _entries;
    private readonly string? _path;

    public VisionSkillBook(List<Entry>? entries = null, string? path = null)
    {
        _entries = entries ?? [];
        _path = path;
    }

    public static string FilePath => Path.Combine(ProfileStore.Directory, "gorunum-skiller.json");

    public static VisionSkillBook Load(string? path = null)
    {
        path ??= FilePath;
        try
        {
            if (File.Exists(path))
                return new VisionSkillBook(System.Text.Json.JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(path)), path);
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { }
        return new VisionSkillBook(path: path);
    }

    /// <summary>What the skill with this picture is (null: not known).</summary>
    public VisionBrain.SkillKind? Find(float[] icon)
    {
        lock (_gate)
        {
            double best = Alike;
            VisionBrain.SkillKind? kind = null;
            foreach (var e in _entries)
                if (Enum.TryParse<VisionBrain.SkillKind>(e.Kind, out var k) && k != VisionBrain.SkillKind.Unknown
                    && Like(icon, e.Icon) is var c && c >= best)
                    (best, kind) = (c, k);
            return kind;
        }
    }

    /// <summary>Learned: kept (in the file when it has one).</summary>
    public void Learn(float[] icon, VisionBrain.SkillKind kind)
    {
        var bytes = icon.Select(v => (byte)Math.Clamp(Math.Round(v), 0, 255)).ToArray();
        void Put(List<Entry> list)
        {
            list.RemoveAll(e => Like(icon, e.Icon) >= Alike);
            list.Add(new Entry { Icon = bytes, Kind = kind.ToString() });
        }
        lock (_gate)
            Put(_entries);
        if (_path == null)
            return;
        var all = SharedFile.Update<List<Entry>>(_path, Put);
        if (all != null)
            lock (_gate)
                _entries = all;
    }

    /// <summary>How alike two pictures are (correlation, 1: the same).</summary>
    internal static double Like(float[] a, IReadOnlyList<float> b) => Like(a, b.Count, i => b[i]);

    private static double Like(float[] a, byte[] b) => Like(a, b.Length, i => b[i]);

    private static double Like(float[] a, int n, Func<int, float> b)
    {
        if (a.Length != n || n == 0)
            return 0;
        double ma = a.Average(), mb = 0;
        for (int i = 0; i < n; i++)
            mb += b(i);
        mb /= n;
        double ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < n; i++)
        {
            double x = a[i] - ma, y = b(i) - mb;
            ab += x * y;
            aa += x * x;
            bb += y * y;
        }
        return aa < 1 || bb < 1 ? 0 : ab / Math.Sqrt(aa * bb);
    }
}
