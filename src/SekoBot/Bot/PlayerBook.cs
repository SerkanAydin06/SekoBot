using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using SekoBot.Config;

namespace SekoBot.Bot;

internal enum PlayerDid { Near, Attack, Kill, Whisper, Sent, Request, Listed }

/// <summary>Something a player did to one of our characters.</summary>
internal sealed record PlayerEvent(DateTime At, string Bot, PlayerDid Did, string Text = "");

internal sealed class PlayerRecord
{
    public DateTime First { get; set; }
    public DateTime Last { get; set; }
    public int Level { get; set; }
    /// <summary>Class and guild, once seen near us.</summary>
    public string About { get; set; } = "";
    /// <summary>How many times each thing was done (the events kept are only the last ones).</summary>
    public Dictionary<PlayerDid, int> Times { get; set; } = [];
    public List<PlayerEvent> Events { get; set; } = [];

    public int Of(PlayerDid did) => Times.GetValueOrDefault(did);
    /// <summary>How much of a danger: a kill weighs most.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public int Danger => Of(PlayerDid.Kill) * 10 + Of(PlayerDid.Attack) * 2;
}

/// <summary>
/// Who the bots met: killed us, attacked, stood beside us, wrote. Read out of every bot's log lines as they reach the
/// computer (tum-gunlukler\oyuncular.json); the first time out of the logs already there.
/// </summary>
internal sealed partial class PlayerBook
{
    public const string FileName = "oyuncular.json";
    internal const int KeepEvents = 60, KeepDays = 90, KeepNearDays = 30;

    public Dictionary<string, PlayerRecord> Players { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"^(\d{4}-\d\d-\d\d) \[(\d\d:\d\d:\d\d)\] (.+)$")]
    private static partial Regex Stamp();
    [GeneratedRegex(@"^🎬 (.+?) \d+ sn'dir yanımızda; video kaydı başladı(?: \(Sv (\d+)(?:, (.+))?\))?\.")]
    private static partial Regex NearLine();
    [GeneratedRegex(@"^⚔ Bir oyuncu saldırıyor \((.+?)\);")]
    private static partial Regex AttackLine();
    [GeneratedRegex(@"^⚔ Karakter oyuncu tarafından öldürüldü \(öldüren: (.+?)(?: \(bizi hedef almıştı\))?\);")]
    private static partial Regex KillLine();
    [GeneratedRegex(@"^💬 Fısıltı — (.+?)(?: \(Sv (\d+)\))?: (.+)$")]
    private static partial Regex WhisperLine();
    [GeneratedRegex(@"^✉ Mesaj (?:gönderildi|yazılıp gönderildi, ama .+?): (.+?) ← ""(.*)""$")]
    private static partial Regex SentLine();
    [GeneratedRegex(@"^(🤝 Takas isteği|👥 Grup daveti|🙋 Arkadaşlık isteği): (.+?)(?: \(Sv (\d+)\))?\.?$")]
    private static partial Regex RequestLine();
    [GeneratedRegex(@"kara listedeki (.+?) görüldü")]
    private static partial Regex ListedLine();

    /// <summary>What a line of <paramref name="bot"/>'s log says about players.</summary>
    /// <returns>Whether something new was written down.</returns>
    public bool Take(string bot, string line, Func<string, bool> ours)
    {
        // Most lines tell nothing about anybody.
        if (!(line.Contains("🎬") || line.Contains('⚔') || line.Contains("💬") || line.Contains('✉') || line.Contains("isteği") || line.Contains("daveti") || line.Contains("kara liste")))
            return false;
        if (Stamp().Match(line.TrimEnd()) is not { Success: true } s
            || !DateTime.TryParseExact(s.Groups[1].Value + " " + s.Groups[2].Value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
            return false;
        string text = s.Groups[3].Value;
        static int Lv(Group g) => g.Success && int.TryParse(g.Value, out int n) ? n : 0;
        if (NearLine().Match(text) is { Success: true } near)
            return Add(near.Groups[1].Value, PlayerDid.Near, "", Lv(near.Groups[2]), near.Groups[3].Value);
        if (AttackLine().Match(text) is { Success: true } attack)
            return Each(attack.Groups[1].Value, PlayerDid.Attack);
        if (KillLine().Match(text) is { Success: true } kill)
            return Each(kill.Groups[1].Value, PlayerDid.Kill);
        if (WhisperLine().Match(text) is { Success: true } whisper)
            return Add(whisper.Groups[1].Value, PlayerDid.Whisper, whisper.Groups[3].Value, Lv(whisper.Groups[2]));
        if (SentLine().Match(text) is { Success: true } sent)
            return Add(sent.Groups[1].Value, PlayerDid.Sent, sent.Groups[2].Value);
        if (RequestLine().Match(text) is { Success: true } request)
            return Add(request.Groups[2].Value, PlayerDid.Request, request.Groups[1].Value[(request.Groups[1].Value.IndexOf(' ') + 1)..], Lv(request.Groups[3]));
        return ListedLine().Match(text) is { Success: true } listed && Add(listed.Groups[1].Value, PlayerDid.Listed);

        bool Each(string names, PlayerDid did)
        {
            bool any = false;
            foreach (string name in names.Split(", ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                any |= Add(name, did);
            return any;
        }

        bool Add(string name, PlayerDid did, string words = "", int level = 0, string about = "")
        {
            name = name.Trim();
            if (name.Length is 0 or > 40 || name.StartsWith("SYS", StringComparison.Ordinal) || string.Equals(name, bot, StringComparison.OrdinalIgnoreCase) || ours(name))
                return false;
            if (!Players.TryGetValue(name, out var p))
                Players[name] = p = new PlayerRecord { First = at };
            var e = new PlayerEvent(at, bot, did, words);
            if (p.Events.Contains(e))
                return false;
            p.Events.Add(e);
            if (p.Events.Count > KeepEvents)
                p.Events.RemoveAt(0);
            p.Times[did] = p.Of(did) + 1;
            (p.First, p.Last) = (at < p.First ? at : p.First, at > p.Last ? at : p.Last);
            if (level > 0)
                p.Level = level;
            if (about.Length > 0)
                p.About = about;
            return true;
        }
    }

    /// <summary>Old acquaintances go: who only stood beside us after a month, everybody after three.</summary>
    internal void Tidy(DateTime now)
    {
        foreach (string old in Players.Where(p => p.Value.Last < now.AddDays(-KeepDays)
                     || p.Value.Last < now.AddDays(-KeepNearDays) && p.Value.Times.Keys.All(d => d == PlayerDid.Near)).Select(p => p.Key).ToList())
            Players.Remove(old);
    }

    // ── The file ──

    private static readonly object Gate = new();
    private static (string Folder, PlayerBook Book, DateTime Stamp)? _open;

    /// <summary>Lines of a bot's log just came (before they are written into its log).</summary>
    public static void Took(string folder, string bot, IReadOnlyList<string> lines)
    {
        lock (Gate)
        {
            var (book, made) = Opened(folder);
            bool any = made;
            foreach (string line in lines)
                any |= book.Take(bot, line, OwnCharacters.Has);
            if (!any)
                return;
            book.Tidy(DateTime.Now);
            string path = Path.Combine(folder, FileName);
            Trouble.WriteSafely(path, JsonSerializer.Serialize(book));
            _open = (folder, book, File.GetLastWriteTimeUtc(path));
        }
    }

    private static (PlayerBook Book, bool Made) Opened(string folder)
    {
        string path = Path.Combine(folder, FileName);
        var stamp = File.GetLastWriteTimeUtc(path);
        if (_open is { } o && o.Folder == folder && o.Stamp == stamp)
            return (o.Book, false);
        var book = Load(path);
        bool made = book == null;
        book ??= FromLogs(folder);
        _open = (folder, book, stamp);
        return (book, made);
    }

    internal static PlayerBook? Load(string path)
    {
        try
        {
            if (!File.Exists(path) || JsonSerializer.Deserialize<PlayerBook>(File.ReadAllText(path)) is not { } book)
                return null;
            book.Players = new(book.Players, StringComparer.OrdinalIgnoreCase);
            return book;
        }
        catch (JsonException) { return null; }
    }

    private static PlayerBook FromLogs(string folder)
    {
        var book = new PlayerBook();
        if (Directory.Exists(folder))
            foreach (string end in new[] { UI.AllLogs.OldEnd, UI.AllLogs.LogEnd })
                foreach (string file in Directory.EnumerateFiles(folder, "*" + end))
                    foreach (string line in Growth.ReadShared(file))
                        book.Take(Path.GetFileName(file)[..^end.Length], line, OwnCharacters.Has);
        return book;
    }

    /// <summary>Everybody met, for the window.</summary>
    public static PlayerBook Read(string folder)
    {
        try { return Load(Path.Combine(folder, FileName)) ?? FromLogs(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new(); }
    }
}
