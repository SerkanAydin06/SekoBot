namespace SekoBot.Pool;

/// <summary>How a pooled file is brought together when two computers changed it.</summary>
internal enum PoolKind
{
    /// <summary>Whole file: the one changed here is sent (the other stays in the pool's history).</summary>
    Whole,
    /// <summary>JSON: both changes kept (<see cref="PoolMerge"/>).</summary>
    Json,
    /// <summary>JSON of counters (heat map): both sides' growth added up.</summary>
    Counters,
    /// <summary>JSON, and on joining the pool the pool's copy is taken (the shared settings: the pool decides).</summary>
    PoolFirst,
}

/// <summary>One kind of file in the pool: where (a path under the data folder, * for any file name), how it is merged,
/// and at least how long between two sendings (files the bot writes every minute aren't sent every minute).</summary>
internal sealed record PoolRule(string Pattern, PoolKind Kind, TimeSpan Gap)
{
    public bool Matches(string path)
    {
        int star = Pattern.IndexOf('*');
        if (star < 0)
            return string.Equals(path, Pattern, StringComparison.OrdinalIgnoreCase);
        string head = Pattern[..star], tail = Pattern[(star + 1)..];
        return path.Length >= head.Length + tail.Length
               && path.StartsWith(head, StringComparison.OrdinalIgnoreCase)
               && path.EndsWith(tail, StringComparison.OrdinalIgnoreCase)
               && !path[head.Length..^tail.Length].Contains('/');
    }
}

/// <summary>
/// What the shared pool holds (the user 2026-12-14: market, maps, items and the general settings, fully shared): paths
/// under the data folder (C:\PARDUS\veri), with '/' between folders as in the pool.
/// </summary>
internal static class PoolFiles
{
    public const string SettingsFile = "ortak-ayarlar.json";

    internal static readonly PoolRule[] Rules =
    [
        // Settings: what everyone plays by (sent at once).
        new(SettingsFile, PoolKind.PoolFirst, TimeSpan.Zero),
        new("esya-ayarlari/*.json", PoolKind.Json, TimeSpan.Zero),
        // Maps: obstacles, roads put on or taken off by hand, the farm areas, the heat map, the NPCs.
        new("gorunum-engeller.json", PoolKind.Json, TimeSpan.Zero),
        new("haritalar/*.yollar-eklenen.json", PoolKind.Json, TimeSpan.Zero),
        new("haritalar/*.yollar-silinen.json", PoolKind.Json, TimeSpan.Zero),
        new("haritalar/*", PoolKind.Whole, TimeSpan.Zero),
        new("alanlar/*.json", PoolKind.Json, TimeSpan.Zero),
        new("alanlar/*.bin", PoolKind.Whole, TimeSpan.FromMinutes(30)),
        new("isi-haritasi.json", PoolKind.Counters, TimeSpan.FromMinutes(15)),
        new("npc-yerleri.json", PoolKind.Json, TimeSpan.FromMinutes(5)),
        // Items: their pictures, what the shop pays, the event items.
        new("gorunum-esya-resimleri-2.json", PoolKind.Json, TimeSpan.FromMinutes(5)),
        new("gorunum-esya-gorselleri/*.png", PoolKind.Whole, TimeSpan.Zero),
        new("gorunum-satis-fiyatlari.json", PoolKind.Json, TimeSpan.FromMinutes(5)),
        new("etkinlik-esyalari.json", PoolKind.Json, TimeSpan.FromMinutes(5)),
        // Market.
        new("pazar/gorunum-pazar.json", PoolKind.Json, TimeSpan.FromMinutes(2)),
        new("gorunum-rotalar.json", PoolKind.Json, TimeSpan.Zero),
    ];

    /// <summary>The rule for a path (the first that fits); null: not pooled.</summary>
    public static PoolRule? RuleOf(string path)
    {
        if (path.EndsWith(".lock", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
            return null;
        return Rules.FirstOrDefault(r => r.Matches(path));
    }

    /// <summary>The pooled files there are on this computer, as pool paths.</summary>
    public static IEnumerable<string> Local(string root)
    {
        var folders = Rules.Select(r => r.Pattern.Contains('/') ? r.Pattern[..r.Pattern.LastIndexOf('/')] : "").Distinct();
        foreach (string folder in folders)
        {
            string dir = folder.Length == 0 ? root : Path.Combine(root, folder.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(dir))
                continue;
            foreach (string file in Directory.EnumerateFiles(dir))
            {
                string path = (folder.Length == 0 ? "" : folder + "/") + Path.GetFileName(file);
                if (RuleOf(path) != null)
                    yield return path;
            }
        }
    }
}
