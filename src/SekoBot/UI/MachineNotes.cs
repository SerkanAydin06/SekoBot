using System.Text.Json;
using SekoBot.Config;
using SekoBot.Native;

namespace SekoBot.UI;

/// <summary>
/// The machines' notes through the shared pool, for when the local network doesn't carry them (the user 2026-12-22: a VPN
/// in one machine, Proton's free one, cuts it off from the local network; "yerel ağ çalışmazsa ortak havuz üzerinden"):
/// every PARDUS in its game writes a small file of its own (<c>makineler\KEY.json</c>, pooled) with what it says on the
/// local network for the IP check; one whose log hasn't reached the computer lately adds its state and the lines that
/// waited (only while the computer's PARDUS listens: it says so in the pool, else nothing would read them).
/// The others read it: its address counts in the IP check like one heard, and the computer's "Tüm günlükler" shows its
/// column. Slower than the local network (a minute or two): the local one goes first, this only fills in.
/// </summary>
internal static class MachineNotes
{
    public const string Folder = "makineler";
    /// <summary>Written this often while the log reaches the computer (only for the IP check), and while it doesn't.</summary>
    internal static readonly TimeSpan Heartbeat = TimeSpan.FromMinutes(3), WhileCut = TimeSpan.FromMinutes(1);
    /// <summary>A note not brought again for this long (the file's time here: the machines' clocks differ) is old.</summary>
    internal static readonly TimeSpan Old = TimeSpan.FromMinutes(7);
    /// <summary>The lines in a note: several minutes of them, so a note the pool missed loses none.</summary>
    internal const int Lines = 250;
    /// <summary>The computer's own note: its PARDUS takes the machines' logs.</summary>
    internal const string HostKey = "bilgisayar";

    /// <summary>One machine's file.</summary>
    /// <param name="Wants">A computer's note: the machines whose screen it asks for (<see cref="ScreenAsk"/>).</param>
    /// <param name="Far">A computer's note: it takes the logs and isn't the VMware computer (the user's laptop at work, 2026-12-22).</param>
    internal sealed record Paper(IpPeers.Note Said, DateTime AtUtc, BotCard? Card = null, string[]? Lines = null, bool Far = false, ScreenWish[]? Wants = null)
    {
        /// <summary>When it came here (the file's time: the machines' clocks differ).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public DateTime CameUtc { get; init; }
    }

    private static DateTime _wroteAt = DateTime.MinValue, _hostAt = DateTime.MinValue;
    private static bool _toldIn;
    private static ScreenWish[] _wants = [];
    private static readonly Dictionary<string, DateTime> PooledAt = [];

    internal static string Dir(string root) => Path.Combine(root, Folder);

    internal static string FileName(string key) => AllLogs.SafeName(key).Replace('#', '-') + ".json";

    /// <summary>Every 2 s from the window: this machine's file written when due.</summary>
    public static void Write(string root, IpPeers.Note mine, DateTime now)
    {
        if (!mine.InGame && !_toldIn)
            return; // not playing here (the computer's own PARDUS): nothing to tell
        var hosts = Hosts(root);
        ScreenAsk.AnswerPool(hosts.SelectMany(h => h.Wants ?? []), AllLogs.CardNow()?.Name ?? "", root);
        // The log goes through the pool when it doesn't reach the computer, or a computer far off (no VMware) takes the logs.
        // One the message server reaches has it at once (LiveLine): the pool only for the others.
        var missing = hosts.Where(h => !LiveLine.Reaches(h.Said.Machine)).ToList();
        bool cut = AllLogs.CutOff(DateTime.UtcNow) && missing.Count > 0, lines = cut || missing.Any(h => h.Far);
        // Out of the game: told at once (else the address would look taken for minutes).
        if (now - _wroteAt < (lines ? WhileCut : Heartbeat) && mine.InGame == _toldIn)
            return;
        _wroteAt = now;
        _toldIn = mine.InGame;
        if (cut)
            AllLogs.DropWaiting(); // they go this way (sent later too they would be twice in the column)
        var paper = lines ? new Paper(mine, DateTime.UtcNow, AllLogs.CardNow(), AllLogs.LastPooled()) : new Paper(mine, DateTime.UtcNow);
        try
        {
            Directory.CreateDirectory(Dir(root));
            Trouble.WriteSafely(Path.Combine(Dir(root), FileName(mine.Key)), JsonSerializer.Serialize(paper));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>On the computer, while it takes the machines' logs: said in the pool now and then.</summary>
    public static void HostBeat(string root, DateTime now)
    {
        if (!AllLogs.Listening)
            return;
        // A screen asked for (or come): said at once.
        var wants = ScreenAsk.Wishes(AllLogs.HostFolder, root);
        if (now - _hostAt < Heartbeat && wants.SequenceEqual(_wants))
            return;
        (_hostAt, _wants) = (now, wants);
        try
        {
            Directory.CreateDirectory(Dir(root));
            string key = HostKey + "-" + Environment.MachineName;
            var said = new IpPeers.Note(IpPeers.Hello, key, Environment.MachineName, "", "", false, DateTime.MinValue);
            bool far = AllLogsNet.HostAddress() == null;
            Trouble.WriteSafely(Path.Combine(Dir(root), FileName(key)), JsonSerializer.Serialize(new Paper(said, DateTime.UtcNow, Far: far, Wants: wants)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// The center alone (no game on this computer, so no IP check going round): says that it takes the logs and shows what
    /// came. Without it the laptop's log stayed away whenever the message server's address was new (the user 2026-12-25).
    /// </summary>
    public static void ForCenter(string root, string folder, DateTime now)
    {
        HostBeat(root, now);
        if (now - _centerAt < TimeSpan.FromSeconds(20))
            return;
        _centerAt = now;
        IntoAllLogs(Others(root, ""), folder);
    }
    private static DateTime _centerAt = DateTime.MinValue;

    /// <summary>The computers that said lately that they take the logs (not this one).</summary>
    internal static List<Paper> Hosts(string root)
    {
        var all = new List<Paper>();
        try
        {
            if (!Directory.Exists(Dir(root)))
                return all;
            foreach (var f in new DirectoryInfo(Dir(root)).GetFiles(HostKey + "*.json"))
            {
                if (DateTime.UtcNow - f.LastWriteTimeUtc > Old)
                    continue;
                try
                {
                    if (JsonSerializer.Deserialize<Paper>(File.ReadAllBytes(f.FullName)) is { } p && p.Said.Machine != Environment.MachineName)
                        all.Add(p);
                }
                catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return all;
    }

    /// <summary>The other machines' notes brought lately (not this one's, not the computer's).</summary>
    public static List<Paper> Others(string root, string myKey)
    {
        var all = new List<Paper>();
        try
        {
            if (!Directory.Exists(Dir(root)))
                return all;
            foreach (var f in new DirectoryInfo(Dir(root)).GetFiles("*.json"))
            {
                if (DateTime.UtcNow - f.LastWriteTimeUtc > Old || f.Length > 512 * 1024)
                    continue;
                try
                {
                    if (JsonSerializer.Deserialize<Paper>(File.ReadAllBytes(f.FullName)) is { Said: { Hello: IpPeers.Hello, Key.Length: > 0 } said } paper
                        && said.Key != myKey && !said.Key.StartsWith(HostKey, StringComparison.Ordinal))
                        all.Add(paper with { CameUtc = f.LastWriteTimeUtc });
                }
                catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return all;
    }

    /// <summary>The pool's notes as peers for the IP check (one heard on the local network goes first).</summary>
    internal static List<IpPeers.Peer> AsPeers(IEnumerable<Paper> papers, IReadOnlyCollection<IpPeers.Peer> heard, DateTime now) =>
        [.. papers.Where(p => heard.All(h => h.Said.Key != p.Said.Key)).Select(p => new IpPeers.Peer(p.Said, now))];

    /// <summary>
    /// On the computer: the columns of the machines whose log came only through the pool. A bot whose state came over the
    /// local network lately is left alone.
    /// </summary>
    public static void IntoAllLogs(IEnumerable<Paper> papers, string folder)
    {
        if (!Directory.Exists(folder))
            return;
        foreach (var p in papers)
        {
            if (p.Card is not { } card || p.Lines is not { } lines)
                continue;
            string name = AllLogs.SafeName(card.Name.Trim().Length > 0 ? card.Name.Trim() : p.Said.Character);
            if (name.Length == 0)
                continue;
            if (PooledAt.TryGetValue(name, out var taken) && taken == p.CameUtc)
                continue; // shown already: an old note isn't news (it stood "canlı" for minutes)
            var state = new FileInfo(Path.Combine(folder, name + AllLogs.StatusEnd));
            // It reaches this computer itself (the local network wrote its state since we did): not twice.
            if (state.Exists && DateTime.UtcNow - state.LastWriteTimeUtc < TimeSpan.FromSeconds(60)
                && state.LastWriteTimeUtc > PooledAt.GetValueOrDefault(name).AddSeconds(3))
                continue;
            try
            {
                var fresh = New(lines, AllLogs.LastSaved(folder, name));
                AllLogs.Save(folder, new BotNews(name, fresh, card with { Name = name, Via = "havuz" }));
                // The column tells how old the news is.
                File.SetLastWriteTimeUtc(state.FullName, p.CameUtc);
                PooledAt[name] = p.CameUtc;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// The lines after the last one in the bot's log here; when that one isn't among them (a pick-up detail the local
    /// network brought, or a long gap), the ones later than it.
    /// </summary>
    internal static string[] New(string[] lines, string? last)
    {
        if (last == null)
            return lines;
        int at = Array.FindLastIndex(lines, l => l.TrimEnd('\r', '\n') == last.TrimEnd('\r', '\n'));
        if (at >= 0)
            return lines[(at + 1)..];
        return Dated(last) ? [.. lines.SkipWhile(l => !Dated(l) || string.CompareOrdinal(l, 0, last, 0, StampLength) <= 0)] : lines;
    }

    /// <summary>"2026-12-23 [00:36:20] …": its first letters sort by time.</summary>
    private const int StampLength = 21;
    internal static bool Dated(string line) => line.Length > StampLength && char.IsAsciiDigit(line[0]) && line[10] == ' ' && line[11] == '[' && line[20] == ']';
}
