using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// A video of the game while another player stands by us (the user, 2026-12-23): someone within <see cref="Near"/> for
/// <see cref="StaysFor"/> starts it; it ends when nobody is near any more, or after <see cref="Longest"/>. The files lie in
/// one folder; the machines send theirs to the computer (<c>UI.AllLogs</c>).
/// </summary>
internal sealed class PlayerVideos(Action<string> log)
{
    /// <summary>World units: 12 m.</summary>
    internal const double Near = 1200;
    internal static readonly TimeSpan StaysFor = TimeSpan.FromSeconds(10), GoneFor = TimeSpan.FromSeconds(8),
        Longest = TimeSpan.FromMinutes(3), SameAgain = TimeSpan.FromMinutes(20);
    /// <summary>The folder never holds more: the oldest go. Those moved into a folder inside it are never touched.</summary>
    internal const long MostBytes = 1L * 1024 * 1024 * 1024;
    /// <summary>A video older than this goes by itself (the user, 2026-12-23: the disks mustn't fill up).</summary>
    internal static readonly TimeSpan KeepFor = TimeSpan.FromDays(7);

    public static string Folder => Path.Combine(ProfileStore.Directory, "videolar");

    private readonly Dictionary<string, (TimeSpan Since, TimeSpan Seen)> _near = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TimeSpan> _filmed = new(StringComparer.OrdinalIgnoreCase);
    private VideoFile? _video;
    private TimeSpan _from, _lastNear;

    public bool Filming => _video != null;

    /// <summary>Who has stood by us long enough, is here now and wasn't filmed lately; null: no one. Kept up at each look.</summary>
    internal string? Staying(IEnumerable<string> near, TimeSpan now)
    {
        foreach (string name in near)
            _near[name] = _near.TryGetValue(name, out var n) && now - n.Seen <= TimeSpan.FromSeconds(3) ? (n.Since, now) : (now, now);
        foreach (string gone in _near.Where(n => now - n.Value.Seen > TimeSpan.FromSeconds(3)).Select(n => n.Key).ToList())
            _near.Remove(gone);
        return _near.Where(n => n.Value.Seen == now && now - n.Value.Since >= StaysFor && !(_filmed.TryGetValue(n.Key, out var at) && now - at < SameAgain))
            .OrderBy(n => n.Value.Since).Select(n => n.Key).FirstOrDefault();
    }

    /// <param name="world">Null: not now (the bot stopped, in the town, the market): a video going on ends.</param>
    public void Tick(Frame frame, WorldSnapshot? world, string me, TimeSpan now)
    {
        if (world == null)
        {
            _near.Clear();
            End();
            return;
        }
        var near = (world.Players ?? []).Where(p => p.Name.Length > 0 && !string.Equals(p.Name, me, StringComparison.OrdinalIgnoreCase)
                && !OwnCharacters.Has(p.Name) && p.Position.DistanceXY(world.Player) <= Near)
            .Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        string? who = Staying(near, now);
        if (near.Count > 0)
            _lastNear = now;
        if (_video == null && who != null)
        {
            _filmed[who] = now;
            (_from, _lastNear) = (now, now);
            string file = Path.Combine(Folder, UI.AllLogs.SafeName($"{DateTime.Now:yyyy-MM-dd HH.mm.ss} - {(me.Length > 0 ? me : "bot")} - {who}.mp4"));
            _video = new VideoFile(file, frame.Width, frame.Height);
            // Two looks at the same moment: they may be gone from the second one (2026-12-24: the bot's whole look was lost by it).
            var player = world.Players?.FirstOrDefault(p => string.Equals(p.Name, who, StringComparison.OrdinalIgnoreCase));
            log($"🎬 {who} {StaysFor.TotalSeconds:0} sn'dir yanımızda; video kaydı başladı{(player == null ? "" : About(player))}.");
        }
        if (_video == null)
            return;
        if (frame.HasPixels)
            _video.Add(frame, now);
        if (now - _lastNear > GoneFor || now - _from > Longest)
            End();
    }

    /// <summary>" (Sv 61, Ninja, Lonca)": who that is, for the log and "Oyuncular".</summary>
    internal static string About(OtherPlayer p) => p.Level is <= 0 or > 999 ? ""
        : $" (Sv {p.Level}{(p.Class.Length > 0 ? ", " + p.Class : "")}{(p.Guild.Length > 0 ? ", " + p.Guild : "")})";

    public void End()
    {
        if (_video is not { } video)
            return;
        _video = null;
        video.End();
        _ = video.Done.ContinueWith(d =>
        {
            log(d.Result ? $"🎬 Video kaydedildi: {Path.GetFileName(video.Path)}" : "🎬 Video kaydedilemedi (Windows'un video yazıcısı çalışmadı).");
            Trim(Folder, MostBytes);
        }, TaskScheduler.Default);
    }

    /// <summary>The videos too old deleted, and the oldest until the folder holds no more than <paramref name="most"/>.</summary>
    internal static void Trim(string folder, long most)
    {
        try
        {
            // The short ones of getting stuck come often: they never push out the others.
            long stuck = 0;
            foreach (var file in new DirectoryInfo(folder).GetFiles($"* - {StuckVideos.Mark}*.mp4").OrderByDescending(f => f.LastWriteTimeUtc))
                if ((stuck += file.Length) > StuckVideos.MostBytes)
                    file.Delete();
            long total = 0;
            foreach (var file in new DirectoryInfo(folder).GetFiles("*.mp4").OrderByDescending(f => f.LastWriteTimeUtc))
                if ((total += file.Length) > most || DateTime.UtcNow - file.LastWriteTimeUtc > KeepFor)
                    file.Delete();
            foreach (var half in new DirectoryInfo(folder).GetFiles("*" + VideoFile.PartEnd).Where(f => DateTime.UtcNow - f.LastWriteTimeUtc > TimeSpan.FromDays(1)))
                half.Delete(); // left unfinished (PARDUS closed in the middle)
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
