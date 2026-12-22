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
    internal const int Lines = 400;
    /// <summary>The computer's own note: its PARDUS takes the machines' logs.</summary>
    internal const string HostKey = "bilgisayar";

    /// <summary>One machine's file.</summary>
    internal sealed record Paper(IpPeers.Note Said, DateTime AtUtc, BotCard? Card = null, string[]? Lines = null);

    private static DateTime _wroteAt = DateTime.MinValue, _hostAt = DateTime.MinValue;
    private static bool _toldIn;
    private static readonly Dictionary<string, string> LastLine = [];

    internal static string Dir(string root) => Path.Combine(root, Folder);

    internal static string FileName(string key) => AllLogs.SafeName(key).Replace('#', '-') + ".json";

    /// <summary>Every 2 s from the window: this machine's file written when due.</summary>
    public static void Write(string root, IpPeers.Note mine, DateTime now)
    {
        if (!mine.InGame && !_toldIn)
            return; // not playing here (the computer's own PARDUS): nothing to tell
        bool cut = AllLogs.CutOff(DateTime.UtcNow) && HostListens(root);
        // Out of the game: told at once (else the address would look taken for minutes).
        if (now - _wroteAt < (cut ? WhileCut : Heartbeat) && mine.InGame == _toldIn)
            return;
        _wroteAt = now;
        _toldIn = mine.InGame;
        var paper = cut ? new Paper(mine, DateTime.UtcNow, AllLogs.CardNow(), AllLogs.TakeWaiting(Lines)) : new Paper(mine, DateTime.UtcNow);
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
        if (now - _hostAt < Heartbeat || !AllLogsNet.State.StartsWith("Botlar bekleniyor", StringComparison.Ordinal))
            return;
        _hostAt = now;
        try
        {
            Directory.CreateDirectory(Dir(root));
            var said = new IpPeers.Note(IpPeers.Hello, HostKey, Environment.MachineName, "", "", false, DateTime.MinValue);
            Trouble.WriteSafely(Path.Combine(Dir(root), FileName(HostKey)), JsonSerializer.Serialize(new Paper(said, DateTime.UtcNow)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The computer's PARDUS said lately that it takes the logs.</summary>
    internal static bool HostListens(string root)
    {
        var f = new FileInfo(Path.Combine(Dir(root), FileName(HostKey)));
        return f.Exists && DateTime.UtcNow - f.LastWriteTimeUtc < Old;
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
                        && said.Key != myKey && said.Key != HostKey)
                        all.Add(paper);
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
            var state = new FileInfo(Path.Combine(folder, name + AllLogs.StatusEnd));
            if (state.Exists && DateTime.UtcNow - state.LastWriteTimeUtc < TimeSpan.FromSeconds(60) && !LastLine.ContainsKey(name))
                continue; // it reaches the computer itself
            var fresh = New(lines, LastLine.GetValueOrDefault(name));
            if (lines.Length > 0)
                LastLine[name] = lines[^1];
            try { AllLogs.Save(folder, new BotNews(name, fresh, card with { Name = name })); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The lines after the last one taken (all of them when it isn't among them).</summary>
    internal static string[] New(string[] lines, string? last)
    {
        if (last == null)
            return lines;
        int at = Array.LastIndexOf(lines, last);
        return at < 0 ? lines : lines[(at + 1)..];
    }
}
