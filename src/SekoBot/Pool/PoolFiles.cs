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
    /// <summary>A profile: merged setting by setting (<see cref="PoolMerge.MergeSettings"/>).</summary>
    Settings,
    /// <summary>The memory mode's market list / price history (<see cref="MarketMerge"/>).</summary>
    Market,
}

/// <summary>One kind of file in the pool: where (a path under the data folder, * for any file name), how it is merged,
/// and at least how long between two sendings (files the bot writes every minute aren't sent every minute).</summary>
/// <param name="Packed">Kept gzipped in the pool, under its name + ".gz" (the market's list: 14 MB, 1.3 MB packed). Under a name of its
/// own: a PARDUS from before doesn't know it and leaves it alone, and what it wrote unpacked is left alone here.</param>
internal sealed record PoolRule(string Pattern, PoolKind Kind, TimeSpan Gap, bool Packed = false)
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
               // No folder in the name, Windows' own kind neither: a name in the pool never leads out of the data folder.
               && path[head.Length..^tail.Length].IndexOfAny(['/', '\\', ':']) < 0;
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
        new("profiller/*.json", PoolKind.Settings, TimeSpan.Zero),
        new(Config.SettingHistory.FileName, PoolKind.Json, TimeSpan.FromMinutes(1)),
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
        new(Bot.ItemPictures.FolderName + "/*.png", PoolKind.Whole, TimeSpan.FromMinutes(5)),
        new("gorunum-satis-fiyatlari.json", PoolKind.Json, TimeSpan.FromMinutes(5)),
        new("etkinlik-esyalari.json", PoolKind.Json, TimeSpan.FromMinutes(5)),
        // The user's own characters (their shops aren't the competition's).
        new(Bot.OwnCharacters.FileName, PoolKind.Json, TimeSpan.Zero),
        new(Bot.BlackList.FileName, PoolKind.Json, TimeSpan.Zero),
        // Market.
        new("pazar/gorunum-pazar.json", PoolKind.Json, TimeSpan.FromMinutes(2)),
        // The memory mode's market, a folder per game server (2026-12-18: every computer's reading in one list).
        new("pazar/*/pazar-shop.json", PoolKind.Market, TimeSpan.FromMinutes(15), Packed: true),
        new("pazar/*/pazar-gecmis-shop.json", PoolKind.Market, TimeSpan.FromMinutes(30), Packed: true),
        new("pazar/*/pazar-firsatlar-shop.json", PoolKind.Json, TimeSpan.FromMinutes(30)),
        new("pazar/*/pazar-satislar-shop.json", PoolKind.Json, TimeSpan.FromMinutes(30), Packed: true),
        // What the memory mode learned on the maps: obstacles, places it couldn't reach, the ways it walked, the skills' timing.
        new("engeller.json", PoolKind.Json, TimeSpan.FromMinutes(5)),
        new("ulasilamaz.json", PoolKind.Json, TimeSpan.FromMinutes(5)),
        new("yuruyus-yollari.json", PoolKind.Json, TimeSpan.FromMinutes(15)),
        new("beceri-bilgisi.json", PoolKind.Json, TimeSpan.FromMinutes(15)),
        new("dogma-sureleri.json", PoolKind.Json, TimeSpan.FromMinutes(15)),
        new("efsun-denemeleri.json", PoolKind.Counters, TimeSpan.FromMinutes(15)),
        // What the mobs drop, and their names (the "Analiz" window).
        new("dusme-kaydi.json", PoolKind.Counters, TimeSpan.FromMinutes(30)),
        new(Bot.MobBook.FileName, PoolKind.Json, TimeSpan.FromMinutes(5)),
        new("gorunum-rotalar.json", PoolKind.Json, TimeSpan.Zero),
        // Each machine's note (IP check, and its log when the local network doesn't carry it): only its own writes it.
        new(UI.LiveLink.FileName, PoolKind.Whole, TimeSpan.Zero),
        new(UI.MachineNotes.Folder + "/*.json", PoolKind.Whole, TimeSpan.FromMinutes(1)),
        // A machine's screen, written only when it was asked for.
        new(UI.ScreenAsk.PoolFolder + "/*.jpg", PoolKind.Whole, TimeSpan.Zero),
    ];

    /// <summary>The rule for a path (the first that fits); null: not pooled.</summary>
    public static PoolRule? RuleOf(string path)
    {
        if (path.EndsWith(".lock", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".bozuk", StringComparison.OrdinalIgnoreCase))
            return null;
        return Rules.FirstOrDefault(r => r.Matches(path));
    }

    internal const string PackedEnd = ".gz";

    /// <summary>The name a file has in the pool.</summary>
    public static string NameInPool(string path) => RuleOf(path)?.Packed == true ? path + PackedEnd : path;

    /// <summary>The file a name in the pool is for; null: none of ours, or the unpacked copy an older PARDUS keeps.</summary>
    public static string? FromPool(string name)
    {
        if (name.EndsWith(PackedEnd, StringComparison.Ordinal) && name[..^PackedEnd.Length] is var path && RuleOf(path)?.Packed == true)
            return path;
        return RuleOf(name) is { Packed: false } ? name : null;
    }

    internal static byte[] Pack(byte[] content)
    {
        using var memory = new MemoryStream();
        using (var gzip = new System.IO.Compression.GZipStream(memory, System.IO.Compression.CompressionLevel.Optimal))
            gzip.Write(content);
        return memory.ToArray();
    }

    internal static byte[] Unpack(byte[] content)
    {
        using var gzip = new System.IO.Compression.GZipStream(new MemoryStream(content), System.IO.Compression.CompressionMode.Decompress);
        using var memory = new MemoryStream();
        gzip.CopyTo(memory);
        return memory.ToArray();
    }

    /// <summary>A folder of the rules as the folders there are ("pazar/*": a folder per game server).</summary>
    private static IEnumerable<string> Expand(string root, string folder)
    {
        int star = folder.IndexOf('*');
        if (star < 0)
        {
            yield return folder;
            yield break;
        }
        string head = folder[..star].TrimEnd('/');
        string dir = Path.Combine(root, head.Replace('/', Path.DirectorySeparatorChar));
        if (!Directory.Exists(dir))
            yield break;
        foreach (string sub in Directory.EnumerateDirectories(dir))
            yield return head + "/" + Path.GetFileName(sub);
    }

    /// <summary>The pooled files there are on this computer, as pool paths.</summary>
    public static IEnumerable<string> Local(string root)
    {
        var folders = Rules.Select(r => r.Pattern.Contains('/') ? r.Pattern[..r.Pattern.LastIndexOf('/')] : "").Distinct()
            .SelectMany(f => Expand(root, f)).Distinct();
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
