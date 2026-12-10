using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// The Metin stones among the mobs on screen (the user, 2026-12-10: "metin taşına öncelik ver; onu bulunca kırana kadar
/// onu kessin"): the mobs' red names read now and then with Windows' text reader ("Üzüntü Metni" is read "Üzüntü Metn");
/// one read so is followed from look to look by its label (a stone doesn't walk: only the screen slides under it).
/// </summary>
internal sealed partial class BotEngine
{
    private sealed class MetinSeen(Point at, TimeSpan seen)
    {
        public Point At = at;
        public TimeSpan Seen = seen;
    }

    private readonly List<MetinSeen> _metinsSeen = [];
    /// <summary>Where the labels read lately were (not read again for a while).</summary>
    private readonly List<(Point At, TimeSpan When)> _mobsAsked = [];
    private Task<List<(Point At, string Name)>>? _mobReading;
    private TimeSpan _mobReadAt = TimeSpan.FromDays(-1), _metinToldAt = TimeSpan.FromDays(-1);

    /// <summary>The names read this often, this many at a time; one label not again for <see cref="MobReadAgain"/>.</summary>
    internal static readonly TimeSpan MobReadEvery = TimeSpan.FromMilliseconds(400), MobReadAgain = TimeSpan.FromSeconds(2);
    private const int MobReadMost = 6;
    /// <summary>A stone's label not seen this long: forgotten (read again when it shows).</summary>
    internal static readonly TimeSpan MetinLost = TimeSpan.FromSeconds(2);

    /// <summary>Where a label is followed by: its start (the green "Lv"), the middle of its height.</summary>
    internal static Point Anchor(Rectangle label) => new(label.Left, label.Top + label.Height / 2);

    private List<ScreenMob> MarkMetins(Frame frame, List<ScreenMob> mobs, TimeSpan now, BotProfile profile)
    {
        if (profile.Metins == MetinMode.Normal)
        {
            _metinsSeen.Clear();
            return mobs;
        }
        int h = frame.Height;
        // The names read: the stones among them kept.
        if (_mobReading is { IsCompleted: true } done)
        {
            _mobReading = null;
            if (done.IsCompletedSuccessfully)
                foreach (var (at, name) in done.Result)
                {
                    if (!ScreenMobNames.IsMetin(name) || _metinsSeen.Any(m => Near(m.At, at, h * 0.03)))
                        continue;
                    _metinsSeen.Add(new MetinSeen(at, now));
                    if (now - _metinToldAt >= TimeSpan.FromSeconds(20))
                    {
                        _metinToldAt = now;
                        _log($"🪨 Ekranda metin taşı tanındı (adı \"{name}\" okundu).");
                    }
                }
        }
        // Followed: the label nearest where it was last (the screen slides a few pixels a look).
        var marked = new List<ScreenMob>(mobs);
        foreach (var stone in _metinsSeen)
        {
            int best = -1;
            double bestD = h * 0.04;
            for (int i = 0; i < marked.Count; i++)
                if (Distance(Anchor(marked[i].Label), stone.At) is var d && d <= bestD)
                    (best, bestD) = (i, d);
            if (best < 0)
                continue;
            marked[best] = marked[best] with { Metin = true };
            stone.At = Anchor(marked[best].Label);
            stone.Seen = now;
        }
        _metinsSeen.RemoveAll(m => now - m.Seen > MetinLost);
        // More read: the ones not read lately, the nearest the character first.
        _mobsAsked.RemoveAll(a => now - a.When >= MobReadAgain);
        if (_mobReading != null || now - _mobReadAt < MobReadEvery)
            return marked;
        var middle = new Point(frame.Width / 2, h / 2);
        var ask = marked.Where(m => !m.Metin && !_mobsAsked.Any(a => Near(a.At, Anchor(m.Label), h * 0.02)))
            .OrderBy(m => Distance(m.Body, middle)).Take(MobReadMost).ToList();
        if (ask.Count == 0)
            return marked;
        _mobReadAt = now;
        var pieces = ask.Select(m => (At: Anchor(m.Label), Piece: ScreenMobNames.Cut(frame, m.Label))).ToList();
        foreach (var (at, _) in pieces)
            _mobsAsked.Add((at, now));
        _mobReading = Task.Run(async () =>
        {
            var names = new List<(Point, string)>();
            foreach (var (at, piece) in pieces)
                names.Add((at, await ScreenMobNames.Read(piece)));
            return names;
        });
        return marked;
    }

    private static bool Near(Point a, Point b, double most) => Distance(a, b) <= most;
    private static double Distance(Point a, Point b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
}
