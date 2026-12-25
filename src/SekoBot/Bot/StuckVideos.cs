using SekoBot.Capture;
using SekoBot.Memory;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// A short video whenever the character gets stuck while farming or on the way to the shop (the user, 2026-12-25: "takılma
/// olunca kayıt alalım mı, görelim sebebini"): the seconds before it too, or the video would only show the character already
/// standing there. What stood in the way is told in the log each time, filmed or not.
/// </summary>
internal sealed class StuckVideos(Action<string> log)
{
    /// <summary>Pushed on without moving this long within the last <see cref="Within"/>: stuck (a short bump isn't).</summary>
    internal static readonly TimeSpan StuckFor = TimeSpan.FromSeconds(2.5), Within = TimeSpan.FromSeconds(8);
    /// <summary>Free again this long: the video ends.</summary>
    internal static readonly TimeSpan FreeFor = TimeSpan.FromSeconds(6), Longest = TimeSpan.FromSeconds(40), SameAgain = TimeSpan.FromMinutes(8);
    /// <summary>The seconds before, from the few pictures taken anyway (two a second), small ones.</summary>
    internal static readonly TimeSpan Before = TimeSpan.FromSeconds(8), BeforeEvery = TimeSpan.FromMilliseconds(450);
    internal const int BeforeWidth = 800;
    /// <summary>In the file's name: these have their own, smaller share of the folder (<see cref="PlayerVideos.Trim"/>).</summary>
    internal const string Mark = "takıldı";
    internal const long MostBytes = 250L * 1024 * 1024;

    private readonly Queue<(TimeSpan At, double Seconds, string What)> _pushes = new();
    private readonly Queue<(Frame Picture, TimeSpan At)> _before = new();
    private TimeSpan? _lookedAt, _filmedAt, _picturedAt;
    private TimeSpan _from, _pushedAt;
    private bool _stuck;
    private double _total;
    private readonly Dictionary<string, double> _why = [];
    private string _doing = "";
    private VideoFile? _video;
    private string? _asked;

    public bool Filming => _video != null;

    /// <summary>From the walk to the shop and back, which has its own eyes for being held up.</summary>
    public void Ask(string why) => Volatile.Write(ref _asked, why);

    /// <param name="running">False (stopped, dead, the market): nothing is watched, a video going on ends.</param>
    /// <param name="blockedBy">What the character pushes against without moving; null: it stands or walks freely.</param>
    /// <param name="free">No other video is being made.</param>
    public void Tick(Frame frame, bool running, string? blockedBy, string doing, bool free, string me, TimeSpan now)
    {
        string? asked = Interlocked.Exchange(ref _asked, null);
        if (!running)
        {
            if (_stuck)
                End(now);
            _pushes.Clear();
            _before.Clear();
            _lookedAt = null;
            return;
        }
        double step = _lookedAt is { } last && now - last < TimeSpan.FromSeconds(1) ? (now - last).TotalSeconds : 0;
        _lookedAt = now;
        if (blockedBy != null)
        {
            _pushes.Enqueue((now, step, blockedBy));
            _pushedAt = now;
            if (_stuck)
                Count(blockedBy, step);
        }
        while (_pushes.TryPeek(out var old) && now - old.At > Within)
            _pushes.Dequeue();
        if (asked != null)
            _pushedAt = now;
        if (!_stuck && (asked != null || _pushes.Sum(p => p.Seconds) >= StuckFor.TotalSeconds))
        {
            _stuck = true;
            (_from, _total, _doing) = (now, 0, doing);
            _why.Clear();
            foreach (var p in _pushes)
                Count(p.What, p.Seconds);
            if (asked != null)
                _why.TryAdd(asked, 0);
            if (free && !(_filmedAt is { } at && now - at < SameAgain))
            {
                _filmedAt = now;
                string file = Path.Combine(PlayerVideos.Folder, UI.AllLogs.SafeName($"{DateTime.Now:yyyy-MM-dd HH.mm.ss} - {(me.Length > 0 ? me : "bot")} - {Mark}.mp4"));
                _video = new VideoFile(file, frame.Width, frame.Height, [.. _before]);
                _before.Clear(); // the video has them now
            }
        }
        if (!_stuck)
        {
            if (frame.HasPixels)
                Keep(frame, now);
            return;
        }
        if (frame.HasPixels)
            _video?.Add(frame, now);
        if (now - _pushedAt > FreeFor || now - _from > Longest)
            End(now);
    }

    private void Count(string what, double seconds)
    {
        _total += seconds;
        _why[what] = _why.GetValueOrDefault(what) + seconds;
    }

    private void Keep(Frame frame, TimeSpan now)
    {
        if (_picturedAt is { } at && now - at < BeforeEvery)
            return;
        byte[]? spare = null;
        while (_before.TryPeek(out var old) && now - old.At > Before)
            spare = _before.Dequeue().Picture.Data;
        _picturedAt = now;
        double by = Math.Min(1.0, (double)BeforeWidth / frame.Width);
        int width = Math.Max(2, (int)(frame.Width * by)), height = Math.Max(2, (int)(frame.Height * by));
        _before.Enqueue((Frame.FromArray(width, height, VideoFile.Scaled(frame, width, height, spare)), now));
    }

    /// <summary>"mob (bize saldıran) 2,1 sn, oyuncu 0,8 sn": what held it up, the longest first.</summary>
    internal static string Why(IReadOnlyDictionary<string, double> why) => string.Join(", ", why.OrderByDescending(w => w.Value).Take(3)
        .Select(w => w.Value >= 0.1 ? $"{w.Key} {w.Value:0.0} sn" : w.Key));

    public void End(TimeSpan now)
    {
        if (!_stuck)
            return;
        _stuck = false;
        _pushes.Clear();
        log($"🚧 Takılma: {(_total >= 0.1 ? $"{_total:0.0} sn ilerlenemedi; " : "")}sebep: {Why(_why)}{(_doing.Length > 0 ? $"; o sırada: {_doing}" : "")}.");
        if (_video is not { } video)
            return;
        _video = null;
        video.End();
        _ = video.Done.ContinueWith(d =>
        {
            log(d.Result ? $"🎬 Takılma videosu kaydedildi: {Path.GetFileName(video.Path)}" : "🎬 Takılma videosu kaydedilemedi (Windows'un video yazıcısı çalışmadı).");
            PlayerVideos.Trim(PlayerVideos.Folder, PlayerVideos.MostBytes);
        }, TaskScheduler.Default);
    }

    /// <summary>What stands nearest in the way walked (world direction; null: anywhere round us), in words.</summary>
    /// <param name="obstacles">Trees and rocks run into before.</param>
    internal static string InFront(Vec3 me, (double X, double Y)? way, IEnumerable<WorldBody> bodies, IEnumerable<Vec3> obstacles)
    {
        // Ahead, not behind; touching (a little more: the positions are a moment old).
        double? Ahead(Vec3 at, double touch)
        {
            double x = at.X - me.X, y = at.Y - me.Y, away = Math.Sqrt(x * x + y * y);
            return away <= touch && (way is not { } w || x * w.X + y * w.Y > away * 0.3) ? away : null;
        }
        var near = bodies.Select(b => (Away: Ahead(b.At, b.Radius + 110), What: b.Player ? "oyuncu" : b.Asleep ? "uyuyan mob" : "bize saldıran mob"))
            .Where(b => b.Away != null).OrderBy(b => b.Away).ToList();
        return near.Count > 0 ? near[0].What
            : obstacles.Any(o => Ahead(o, 200) != null) ? "bilinen engel (ağaç, kaya, duvar)"
            : "görünmeyen engel (yakında mob ya da oyuncu yok)";
    }
}
