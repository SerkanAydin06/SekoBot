namespace SekoBot.Vision;

/// <summary>
/// Where the character is, from the little map alone (no memory): how far its ground slid look by look is summed
/// (its pixels from where the bot started; x east, y south). So the small errors of each look don't add up, the
/// ground is also kept every few steps (marks) and each look is matched against the oldest mark near: back near the
/// start, the place is as sure as at the start. Seen: one pixel of the little map is ~66 of the game's units
/// (0.66 m), at a game window 1000 px high.
/// </summary>
internal sealed class MinimapTracker
{
    /// <summary>The game's units (1 m = 100) in one pixel of the little map, at a window 1000 px high.</summary>
    public const double UnitsPerPixel = 65.7;
    /// <summary>The ground slid at most this far (its pixels) between two looks (looked ~2.5 times a second).</summary>
    internal const int MostSlide = 12;
    /// <summary>Looks this alike: the slide is believed.</summary>
    internal const double Least = 0.85;
    /// <summary>A mark kept each this many pixels walked; matched against while within <see cref="MarkReach"/>.</summary>
    internal const double MarkEvery = 25, MarkReach = 40;
    private const int MostMarks = 400;
    /// <summary>This many looks in a row not believed: the place isn't known (till a mark is found again).</summary>
    internal const int LostAfter = 8;

    private ScreenMinimap.Disk? _last;
    private readonly List<(ScreenMinimap.Disk Disk, int X, int Y)> _marks = [];
    private int _misses;

    public int X { get; private set; }
    public int Y { get; private set; }
    /// <summary>The place is known (the start seen, the last looks believed).</summary>
    public bool Known { get; private set; }
    /// <summary>New marks kept (not on a trip: a place gone wrong on the way kept the town's ground as the farm area's,
    /// 2026-12-13 22:50).</summary>
    public bool Keeps { get; set; } = true;

    /// <summary>The marks kept (the ground every few steps, where it was): saved with the farm area.</summary>
    public IReadOnlyList<(ScreenMinimap.Disk Disk, int X, int Y)> Marks => _marks;

    /// <summary>
    /// The first look matched against the marks of a farm area kept from before: found (alike enough round one of
    /// them), the place is that area's and its marks are used from now on.
    /// </summary>
    public bool Recognize(ScreenMinimap.Disk disk, IReadOnlyList<(ScreenMinimap.Disk Disk, int X, int Y)> saved)
    {
        double best = Least;
        (int X, int Y)? found = null;
        foreach (var mark in saved)
        {
            var (dx, dy, alike) = ScreenMinimap.SlideNear(mark.Disk, disk, 0, 0, RecognizeReach);
            if (alike > best)
                (best, found) = (alike, (mark.X - dx, mark.Y - dy));
        }
        if (found is not { } at)
            return false;
        Reset();
        _marks.AddRange(saved);
        (X, Y) = at;
        _last = disk;
        Known = true;
        return true;
    }

    /// <summary>The marks within <paramref name="reach"/> (pixels) of a place.</summary>
    public static List<(ScreenMinimap.Disk Disk, int X, int Y)> Round(IReadOnlyList<(ScreenMinimap.Disk Disk, int X, int Y)> marks,
        Point at, double reach) =>
        [.. marks.Where(m => Math.Sqrt(Math.Pow(m.X - at.X, 2) + Math.Pow(m.Y - at.Y, 2)) <= reach)];

    /// <summary>A kept area is found from this far from one of its marks (pixels of the little map; ~16 m).</summary>
    internal const int RecognizeReach = 24;

    /// <summary>Pixels of the little map in one metre, at a window this high.</summary>
    public static double PixelsPerMetre(int height) => 100 / UnitsPerPixel * height / 1000.0;

    /// <summary>The place put right from elsewhere (the M map): the marks and the last look kept.</summary>
    public void MoveTo(int x, int y)
    {
        (X, Y) = (x, y);
        _misses = 0;
        Known = true;
    }

    public void Reset()
    {
        _last = null;
        _marks.Clear();
        _misses = 0;
        X = Y = 0;
        Known = false;
    }

    /// <summary>One look at the little map: the place moved on by how its ground slid.</summary>
    public void Feed(ScreenMinimap.Disk disk)
    {
        if (_last == null || _marks.Count == 0)
        {
            Reset();
            _last = disk;
            _marks.Add((disk, 0, 0));
            Known = true;
            return;
        }
        var (dx, dy, alike) = ScreenMinimap.Slide(_last, disk, MostSlide);
        bool slid = alike >= Least;
        if (slid)
        {
            // The ground slid one way: the character walked the other.
            X -= dx;
            Y -= dy;
            _misses = 0;
        }
        else
            _misses++;
        _last = disk;
        // The oldest mark near: matched against it (where it should be found looked round, wider when lost).
        bool marked = false;
        foreach (var mark in _marks)
        {
            if (Math.Sqrt(Math.Pow(mark.X - X, 2) + Math.Pow(mark.Y - Y, 2)) > MarkReach + (slid ? 0 : 15))
                continue;
            var (mx, my, at) = ScreenMinimap.SlideNear(mark.Disk, disk, mark.X - X, mark.Y - Y, slid ? 3 : 12);
            if (at < Least)
                continue;
            X = mark.X - mx;
            Y = mark.Y - my;
            marked = true;
            _misses = 0;
            break;
        }
        if (_misses >= LostAfter)
            Known = false;
        else if (slid || marked)
            Known = true;
        if (Keeps && Known && slid && _marks.Count < MostMarks &&
            _marks.All(m => Math.Sqrt(Math.Pow(m.X - X, 2) + Math.Pow(m.Y - Y, 2)) >= MarkEvery))
            _marks.Add((disk, X, Y));
    }
}
