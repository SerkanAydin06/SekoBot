using SekoBot.Config;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// The farm area by the little map (no memory): where the bot started is its middle, the area's limit (Alan sınırı,
/// metres) is kept. The little map's north is always up but the camera turns, so which way the direction keys walk
/// on it is learned while walking (the keys held against how far the place moved).
/// </summary>
internal sealed partial class VisionBrain
{
    /// <summary>The angle from the direction keys' way (screen: x right, y down) to the little map's (x east, y south);
    /// null: not known (the camera turned). Believed after two looks that agree.</summary>
    private double? _heading;
    private int _headingVotes, _headingOdd;
    /// <summary>When the direction keys held last changed (a look is learned from only if they didn't since the one
    /// before it).</summary>
    private TimeSpan _movesChangedAt;
    private MapFix? _lastFix;
    /// <summary>The farm area's middle (where the bot started on the little map).</summary>
    private Point? _home;
    private bool _returning;
    private TimeSpan _returnSince;
    /// <summary>A spot to walk to on the little map (a mob's dot, or somewhere in the area), since when.</summary>
    private (double X, double Y)? _mapGoal;
    private TimeSpan _mapGoalSince;
    private bool _mapGoalIsMob;
    /// <summary>Mob dots walked to and not reached: left a while (on the little map).</summary>
    private readonly List<(double X, double Y, TimeSpan Until)> _triedSpots = [];
    private bool _toldLearning;

    /// <summary>Two looks agree on how far the keys turn: walking by the little map can be done.</summary>
    internal bool HeadingKnown => _heading != null && _headingVotes >= 2;
    internal double? Heading => _heading;
    internal Point? Home => _home;
    internal bool Returning => _returning;

    /// <summary>The way the keys walk agreed on within this (each new look moves it this much of the way).</summary>
    private const double HeadingAgree = 50 * Math.PI / 180, HeadingStep = 0.3;
    /// <summary>The ground must have moved this far between two looks (its pixels) to learn from it.</summary>
    private const double LearnMoved = 1.5;
    /// <summary>Back in the area: when this much of its limit from its middle.</summary>
    internal const double BackInside = 0.6;
    /// <summary>A mob dot not reached in this long is left a while.</summary>
    internal static readonly TimeSpan MapGoalMost = TimeSpan.FromSeconds(25);

    private void ResetArea()
    {
        _heading = null;
        _headingVotes = _headingOdd = 0;
        _lastFix = null;
        _home = null;
        _returning = false;
        _mapGoal = null;
        _triedSpots.Clear();
        _toldLearning = false;
    }

    /// <summary>The camera turned: which way the keys walk on the little map isn't known any more.</summary>
    private void CameraTurned(TimeSpan now)
    {
        _heading = null;
        _headingVotes = _headingOdd = 0;
        _movesChangedAt = now;
    }

    /// <summary>A new look at the little map: the area's middle (the first one), and which way the keys held walk.</summary>
    private void Learn(VisionView view)
    {
        if (view.Map is not { } fix)
            return;
        _home ??= new Point(fix.X, fix.Y);
        if (_lastFix is { } was && fix.At > was.At)
        {
            double mx = fix.X - was.X, my = fix.Y - was.Y;
            var (kx, ky) = KeyWay(_moves, profile());
            if ((kx != 0 || ky != 0) && _movesChangedAt <= was.At - TimeSpan.FromMilliseconds(150) && mx * mx + my * my >= LearnMoved * LearnMoved)
            {
                double sample = Wrap(Math.Atan2(my, mx) - Math.Atan2(ky, kx));
                if (_heading is not double h)
                    (_heading, _headingVotes, _headingOdd) = (sample, 1, 0);
                else if (Wrap(sample - h) is var diff && Math.Abs(diff) <= HeadingAgree)
                {
                    _heading = Wrap(h + HeadingStep * diff);
                    _headingVotes++;
                    _headingOdd = 0;
                }
                // Three looks in a row another way: the camera was turned (by hand); learned again.
                else if (++_headingOdd >= 3)
                    (_heading, _headingVotes, _headingOdd) = (sample, 1, 0);
            }
        }
        if (_lastFix == null || fix.At > _lastFix.At)
            _lastFix = fix;
    }

    private static double Wrap(double a)
    {
        while (a > Math.PI) a -= 2 * Math.PI;
        while (a <= -Math.PI) a += 2 * Math.PI;
        return a;
    }

    /// <summary>The way the direction keys held walk, on the screen (x right, y down).</summary>
    internal static (int X, int Y) KeyWay(IEnumerable<Keys> keys, BotProfile p)
    {
        int x = 0, y = 0;
        foreach (var k in keys)
        {
            if (k == p.Keys.MoveForward) y--;
            else if (k == p.Keys.MoveBack) y++;
            else if (k == p.Keys.MoveLeft) x--;
            else if (k == p.Keys.MoveRight) x++;
        }
        return (x, y);
    }

    /// <summary>The direction keys towards a way on the little map (the nearest of the eight ways).</summary>
    private HashSet<Keys> MapWay(double mx, double my, BotProfile p)
    {
        double a = -(_heading ?? 0), kx = mx * Math.Cos(a) - my * Math.Sin(a), ky = mx * Math.Sin(a) + my * Math.Cos(a);
        return Towards(kx, ky, Math.Sqrt(kx * kx + ky * ky) * 0.38, p);
    }

    /// <summary>A way on the screen as a way on the little map.</summary>
    private (double X, double Y) ScreenToMap(double sx, double sy)
    {
        double a = _heading ?? 0;
        return (sx * Math.Cos(a) - sy * Math.Sin(a), sx * Math.Sin(a) + sy * Math.Cos(a));
    }

    /// <summary>The area's limit in pixels of the little map (0: no limit).</summary>
    private static double AreaPx(BotProfile p, int height) => p.LeashMeters <= 0 ? 0 : p.LeashMeters * MinimapTracker.PixelsPerMetre(height);

    /// <summary>
    /// A mob on screen may be gone for: always but near the area's limit, where only those not further out are
    /// (by which way they are on the little map).
    /// </summary>
    private bool InArea(Point body, VisionView view, BotProfile p)
    {
        double r = AreaPx(p, view.State.Height);
        if (r <= 0 || view.Map is not { } fix || _home is not Point home || !HeadingKnown)
            return true;
        double ox = fix.X - home.X, oy = fix.Y - home.Y, d = Math.Sqrt(ox * ox + oy * oy);
        if (d < r * 0.75)
            return true;
        var me = Feet(view.State);
        var (mx, my) = ScreenToMap(body.X - me.X, body.Y - me.Y);
        double m = Math.Sqrt(mx * mx + my * my);
        return m < 1 || mx * ox + my * oy <= 0.3 * m * d;
    }

    /// <summary>
    /// Out of the farm area (further from its middle than the limit): walked back till well inside, nothing else done
    /// but fighting back a mob that hits (true: done this tick).
    /// </summary>
    private bool Leash(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions, bool hit)
    {
        int h = view.State.Height;
        double r = AreaPx(p, h);
        if (r <= 0 || view.Map is not { } fix || _home is not Point home)
        {
            _returning = false;
            return false;
        }
        double ox = home.X - fix.X, oy = home.Y - fix.Y, d = Math.Sqrt(ox * ox + oy * oy);
        double perMetre = MinimapTracker.PixelsPerMetre(h);
        if (!_returning && d > r)
        {
            _returning = true;
            _returnSince = now;
            _stillSince = null;
            _goal = null;
            _lastItem = null;
            actions.Add(new NoteAction($"🧭 Farm alanının dışına çıkıldı (merkeze {d / perMetre:0} m, sınır {p.LeashMeters:0} m); merkeze dönülüyor."));
        }
        else if (_returning && d < r * BackInside)
        {
            _returning = false;
            Release(actions, p);
            actions.Add(new NoteAction("🧭 Farm alanına dönüldü; farma devam ediliyor."));
            Enter(BotPhase.Searching, now);
            return false;
        }
        if (!_returning)
            return false;
        // Hit on the way: the mob hitting is fought (it follows anyway).
        if (hit && view.State.HasTarget)
            return false;
        if (_attackHeld)
        {
            actions.Add(new KeyUpAction(p.Keys.Attack));
            _attackHeld = false;
        }
        Enter(BotPhase.Returning, now);
        WalkMap(ox, oy, view, now, p, actions, "farm alanına dönerken yürüyemiyor");
        return true;
    }

    /// <summary>
    /// Walks a way on the little map; which way the keys walk not known yet (the camera turned): forward a moment to
    /// learn it. Stuck (the ground still): stepped back and turned.
    /// </summary>
    private void WalkMap(double mx, double my, VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions, string stuck)
    {
        if (_attackHeld)
        {
            actions.Add(new KeyUpAction(p.Keys.Attack));
            _attackHeld = false;
        }
        if (!HeadingKnown)
        {
            if (!_toldLearning)
            {
                _toldLearning = true;
                actions.Add(new NoteAction("🧭 Tuşların küçük haritada hangi yöne yürüttüğü öğreniliyor (biraz ileri yürünüyor)."));
            }
            SetMoves([p.Keys.MoveForward], actions);
        }
        else
            SetMoves(MapWay(mx, my, p), actions);
        if (view.Slide == 0)
            _stillSince ??= now;
        else if (view.Slide > 0)
            _stillSince = null;
        if (_stillSince is { } still && now - still >= StuckAfter)
        {
            Release(actions, p);
            Unstick(view, now, p, actions, stuck);
        }
    }

    /// <summary>
    /// No mob on screen: to the nearest mob the little map shows inside the area (its green dots), else to a spot
    /// somewhere in the area (instead of turning the camera round). False: the little map isn't read.
    /// </summary>
    private bool MapRoam(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions)
    {
        if (view.Map is not { } fix || _home is not Point home)
            return false;
        int h = view.State.Height;
        double r = AreaPx(p, h);
        _triedSpots.RemoveAll(t => t.Until <= now);
        (double X, double Y)? mob = null;
        double best = double.MaxValue;
        foreach (var m in fix.Mobs)
        {
            double x = fix.X + m.X, y = fix.Y + m.Y;
            if (r > 0 && Math.Sqrt(Math.Pow(x - home.X, 2) + Math.Pow(y - home.Y, 2)) > r * 0.95)
                continue;
            if (_triedSpots.Any(t => Math.Sqrt(Math.Pow(t.X - x, 2) + Math.Pow(t.Y - y, 2)) <= 10))
                continue;
            double d = Math.Sqrt(m.X * m.X + m.Y * m.Y);
            if (d < best)
                (best, mob) = (d, (x, y));
        }
        if (mob is { } to)
        {
            // A new mob dot (not the one walked to, which moves a little): its time counted from now.
            if (!_mapGoalIsMob || _mapGoal is not { } was || Math.Sqrt(Math.Pow(was.X - to.X, 2) + Math.Pow(was.Y - to.Y, 2)) > 12)
            {
                _mapGoalSince = now;
                actions.Add(new NoteAction($"🧭 Ekranda mob yok; küçük haritadaki en yakın moba ({best / MinimapTracker.PixelsPerMetre(h):0} m) yürünüyor."));
            }
            _mapGoal = to;
            _mapGoalIsMob = true;
            if (now - _mapGoalSince > MapGoalMost)
            {
                _triedSpots.Add((to.X, to.Y, now + TimeSpan.FromSeconds(60)));
                _mapGoal = null;
                actions.Add(new NoteAction("🧭 Haritadaki moba varılamadı; bir süre başka mobla devam."));
                Release(actions, p);
                return true;
            }
        }
        else
        {
            // No mob on the little map either: a spot somewhere in the area (a new one once there, or after a while).
            if (_mapGoalIsMob || _mapGoal is not { } spot || Math.Sqrt(Math.Pow(spot.X - fix.X, 2) + Math.Pow(spot.Y - fix.Y, 2)) < 5
                || now - _mapGoalSince > TimeSpan.FromSeconds(20))
            {
                double angle = Random.Shared.NextDouble() * 2 * Math.PI;
                double reach = r > 0 ? r * 0.6 * Math.Sqrt(Random.Shared.NextDouble()) : 40;
                double cx = r > 0 ? home.X : fix.X, cy = r > 0 ? home.Y : fix.Y;
                _mapGoal = (cx + reach * Math.Cos(angle), cy + reach * Math.Sin(angle));
                _mapGoalSince = now;
                _mapGoalIsMob = false;
            }
        }
        var goal = _mapGoal!.Value;
        Enter(BotPhase.Moving, now);
        WalkMap(goal.X - fix.X, goal.Y - fix.Y, view, now, p, actions, "haritadaki hedefe yürüyemiyor");
        return true;
    }
}
