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
    /// <summary>A spot somewhere in the area walked to (no mob on screen), since when.</summary>
    private (double X, double Y)? _mapGoal;
    private TimeSpan _mapGoalSince;
    private bool _toldLearning;
    /// <summary>Learning the keys' way: which key is held (forward, right, back, left in turn) and where the little map's
    /// place was when it began; the place still a while: the next key (2026-12-14: the forward key walked into a bridge's
    /// railing, the place never moved, the way never learned, the bot stood there for over an hour).</summary>
    private int _learnTurn;
    private (double X, double Y, TimeSpan At)? _learnFrom;
    internal static readonly TimeSpan LearnTurnAfter = TimeSpan.FromSeconds(2.5);

    /// <summary>Two looks agree on how far the keys turn: walking by the little map can be done.</summary>
    internal bool HeadingKnown => _heading != null && _headingVotes >= 2;
    internal double? Heading => _heading;
    internal Point? Home => _home;
    internal bool Returning => _returning;
    /// <summary>Walking back to the farm area since (null: not walking back).</summary>
    internal TimeSpan? ReturningSince => _returning ? _returnSince : null;

    /// <summary>The way the keys walk agreed on within this (each new look moves it this much of the way).</summary>
    private const double HeadingAgree = 50 * Math.PI / 180, HeadingStep = 0.3;
    /// <summary>The ground must have moved this far between two looks (its pixels) to learn from it.</summary>
    private const double LearnMoved = 1.5;
    /// <summary>Back in the area: when this much of its limit from its middle.</summary>
    internal const double BackInside = 0.4;

    private void ResetArea()
    {
        _heading = null;
        _headingVotes = _headingOdd = 0;
        (_learnTurn, _learnFrom) = (0, null);
        _lastFix = null;
        _home = null;
        _returning = false;
        _mapGoal = null;
        _toldLearning = false;
        _badSpots.Clear();
        _trail.Clear();
        _facing = null;
        _movedFix = null;
        _keysHeldSince = _leafySince = null;
        _outUntil = TimeSpan.Zero;
    }

    /// <summary>The camera turned: which way the keys walk on the little map isn't known any more.</summary>
    private void CameraTurned(TimeSpan now)
    {
        _heading = null;
        _headingVotes = _headingOdd = 0;
        (_learnTurn, _learnFrom) = (0, null);
        _movesChangedAt = now;
    }

    /// <summary>A new look at the little map: the area's middle (the first one), and which way the keys held walk.</summary>
    private void Learn(VisionView view)
    {
        if (view.Map is not { } fix)
            return;
        _home = fix.Home;
        Trail(fix);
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
    private HashSet<Keys> MapWay(double mx, double my, BotProfile p, VisionView? view = null, List<BotAction>? actions = null)
    {
        double a = -(_heading ?? 0), kx = mx * Math.Cos(a) - my * Math.Sin(a), ky = mx * Math.Sin(a) + my * Math.Cos(a);
        // A mob standing in the way on the screen: gone around (the way's length kept).
        if (view != null && actions != null)
            (kx, ky) = AroundMobs(kx, ky, view, null, actions);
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
    /// <summary>Within this share of the limit mobs are gone to any way; further out only back towards the middle.</summary>
    internal const double CoreShare = 0.5;

    private bool InArea(Point body, VisionView view, BotProfile p)
    {
        double r = AreaPx(p, view.State.Height);
        if (r <= 0 || view.Map is not { } fix || _home is not Point home || !HeadingKnown)
            return true;
        // Where the mob stands on the little map known (the screen's scale learned): only mobs well inside the area
        // (the user: "alan içinde olan mobları boş bırakmayacak", "sınır dışındaki moblara yaklaşmaması lazım").
        if (MobOnMap(body, view) is { } mob)
            return Math.Sqrt(Math.Pow(mob.X - home.X, 2) + Math.Pow(mob.Y - home.Y, 2)) <= r * MobAreaShare;
        double ox = fix.X - home.X, oy = fix.Y - home.Y, d = Math.Sqrt(ox * ox + oy * oy);
        // Not known yet: past half the limit only mobs back towards the middle (or across) are gone to.
        if (d < r * CoreShare)
            return true;
        var me = Feet(view.State);
        var (mx, my) = ScreenToMap(body.X - me.X, body.Y - me.Y);
        double m = Math.Sqrt(mx * mx + my * my);
        return m < 1 || mx * ox + my * oy <= 0;
    }

    /// <summary>Mobs gone to only this far from the area's middle (of its limit): none at its edge.</summary>
    internal const double MobAreaShare = 0.85;

    /// <summary>Little map pixels per screen pixel (learned: the ground's slide against the little map's move); null:
    /// not yet.</summary>
    private double? _mapPerScreen;
    private readonly List<double> _scaleSamples = [];
    internal double? MapPerScreen => _mapPerScreen;

    /// <summary>A second's ground slide against the little map's move: the scale from a few that agree (the middle
    /// one). A note when first known.</summary>
    public string? ScreenScaleSample(double sample, int height)
    {
        // Seen mistaken (a window, a mob passing over the ground): far off what a screen can be (2–60 m high).
        double perMetre = MinimapTracker.PixelsPerMetre(height);
        double metresHigh = sample * height / perMetre;
        if (metresHigh is < 2 or > 60)
            return null;
        _scaleSamples.Add(sample);
        while (_scaleSamples.Count > 21)
            _scaleSamples.RemoveAt(0);
        if (_scaleSamples.Count < 5)
            return null;
        bool first = _mapPerScreen == null;
        _mapPerScreen = _scaleSamples.Order().ElementAt(_scaleSamples.Count / 2);
        return first ? $"📏 Ekranın ölçüsü öğrenildi (ekranın yüksekliği ≈ {_mapPerScreen * height / perMetre:0} m): moblardan sadece farm alanının içindekilere gidilecek." : null;
    }

    /// <summary>Where a mob on screen stands on the little map (null: the scale or the place not known).</summary>
    private (double X, double Y)? MobOnMap(Point body, VisionView view)
    {
        if (_mapPerScreen is not double k || view.Map is not { } fix || !HeadingKnown)
            return null;
        var me = Feet(view.State);
        var (mx, my) = ScreenToMap(body.X - me.X, body.Y - me.Y);
        return (fix.X + mx * k, fix.Y + my * k);
    }

    /// <summary>
    /// Out of the farm area (further from its middle than the limit): walked back till well inside, nothing else done
    /// but fighting back a mob that hits (true: done this tick).
    /// </summary>
    private bool Leash(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions, bool hit)
    {
        int h = view.State.Height;
        double r = AreaPx(p, h);
        // Going out to empty the bag (and while out there), or after an important item a little way out: not walked back.
        if (r <= 0 || view.Map is not { } fix || _home is not Point home || _trip != null || GoOutside || ChasingPrecious(view, p))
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
            SetMoves([LearnKey(view, now, p, actions)], actions);
        }
        else
        {
            _learnFrom = null;
            SetMoves(MapWay(mx, my, p, view, actions), actions);
        }
        // On a trip the M map's window lies still on the screen (the ground's slide misread): stuck told by the little
        // map instead (Trip).
        if (_trip != null)
            return;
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

    /// <summary>The key held to learn the keys' way: forward first; the little map's place still for
    /// <see cref="LearnTurnAfter"/> (something in the way): the next one (right, back, left).</summary>
    private Keys LearnKey(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions)
    {
        if (view.Map is { } fix)
        {
            if (_learnFrom is not { } from)
                _learnFrom = (fix.X, fix.Y, now);
            else if (now - from.At >= LearnTurnAfter)
            {
                if (Math.Abs(fix.X - from.X) + Math.Abs(fix.Y - from.Y) < 3)
                {
                    _learnTurn++;
                    actions.Add(new NoteAction("🧭 Bu yöne yürünemiyor (küçük haritada yer değişmiyor); yön öğrenmek için başka tuşla deneniyor."));
                }
                _learnFrom = (fix.X, fix.Y, now);
            }
        }
        return (_learnTurn % 4) switch
        {
            1 => p.Keys.MoveRight,
            2 => p.Keys.MoveBack,
            3 => p.Keys.MoveLeft,
            _ => p.Keys.MoveForward,
        };
    }

    /// <summary>
    /// No mob on screen: walked to a spot somewhere in the area (a new one once there, or after a while), kept off the
    /// spots marked bad (trees the character got caught in). The little map's dots aren't mobs (the user: mobs show
    /// only in the game's picture). False: the little map isn't read.
    /// </summary>
    private bool MapRoam(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions)
    {
        if (view.Map is not { } fix || _home is not Point home)
            return false;
        int h = view.State.Height;
        double r = AreaPx(p, h);
        if (_mapGoal is not { } spot || Math.Sqrt(Math.Pow(spot.X - fix.X, 2) + Math.Pow(spot.Y - fix.Y, 2)) < 5
            || now - _mapGoalSince > TimeSpan.FromSeconds(20))
        {
            _mapGoal = Wander(fix, home, r);
            _mapGoalSince = now;
        }
        var goal = _mapGoal!.Value;
        Enter(BotPhase.Moving, now);
        WalkMap(goal.X - fix.X, goal.Y - fix.Y, view, now, p, actions, "alanda dolaşırken yürüyemiyor");
        return true;
    }

    /// <summary>Where on the little map how many mobs were seen lately (a second apart): the roam goes back to where
    /// they were many (the user: it killed the many at the start, then stayed where there were few).</summary>
    private readonly List<(double X, double Y, int Count, TimeSpan At)> _mobsSeen = [];
    private TimeSpan _mobsNotedAt;
    private static readonly TimeSpan MobsKept = TimeSpan.FromMinutes(10);

    private void NoteMobs(VisionView view, TimeSpan now)
    {
        if (view.Map is not { } fix || now - _mobsNotedAt < TimeSpan.FromSeconds(1))
            return;
        _mobsNotedAt = now;
        _mobsSeen.RemoveAll(m => now - m.At > MobsKept);
        if (view.Mobs.Count > 0)
            _mobsSeen.Add((fix.X, fix.Y, view.Mobs.Count, now));
    }

    /// <summary>The spot of the area where the most mobs were seen lately (not here; null: none known).</summary>
    private (double X, double Y)? Busiest(MapFix fix, Point home, double r, TimeSpan now)
    {
        (double X, double Y)? best = null;
        double bestScore = 2.5; // at least three mobs seen there
        foreach (var m in _mobsSeen)
        {
            if (Math.Sqrt(Math.Pow(m.X - fix.X, 2) + Math.Pow(m.Y - fix.Y, 2)) < 10)
                continue; // here (none now): elsewhere
            if (r > 0 && Math.Sqrt(Math.Pow(m.X - home.X, 2) + Math.Pow(m.Y - home.Y, 2)) > r * 0.6)
                continue;
            if (_badSpots.Any(b => SegmentDistance(b, fix.X, fix.Y, m.X, m.Y) < BadReach * 1.5))
                continue;
            // The mobs come back where they were killed: seen a few minutes ago counts as much.
            double score = m.Count * (1 - (now - m.At).TotalMinutes / MobsKept.TotalMinutes * 0.5);
            if (score > bestScore)
                (best, bestScore) = ((m.X, m.Y), score);
        }
        return best;
    }

    /// <summary>A spot to walk to in the area: where mobs were many lately, else any — not on a bad spot, nor with
    /// one on the straight way there.</summary>
    private (double X, double Y) Wander(MapFix fix, Point home, double r)
    {
        if (Busiest(fix, home, r, _now) is { } busy)
        {
            _mobsSeen.RemoveAll(m => Math.Abs(m.X - busy.X) < 1 && Math.Abs(m.Y - busy.Y) < 1); // not chosen again at once
            return busy;
        }
        (double X, double Y) pick = (fix.X, fix.Y);
        for (int tries = 0; tries < 20; tries++)
        {
            double angle = Random.Shared.NextDouble() * 2 * Math.PI;
            double reach = r > 0 ? r * 0.45 * Math.Sqrt(Random.Shared.NextDouble()) : 20 + 30 * Random.Shared.NextDouble();
            double cx = r > 0 ? home.X : fix.X, cy = r > 0 ? home.Y : fix.Y;
            pick = (cx + reach * Math.Cos(angle), cy + reach * Math.Sin(angle));
            if (!_badSpots.Any(b => SegmentDistance(b, fix.X, fix.Y, pick.X, pick.Y) < BadReach * 1.5))
                return pick;
        }
        return pick;
    }

    private static double SegmentDistance(Point b, double x0, double y0, double x1, double y1)
    {
        double dx = x1 - x0, dy = y1 - y0, len = dx * dx + dy * dy;
        double t = len <= 0 ? 0 : Math.Clamp(((b.X - x0) * dx + (b.Y - y0) * dy) / len, 0, 1);
        return Math.Sqrt(Math.Pow(x0 + t * dx - b.X, 2) + Math.Pow(y0 + t * dy - b.Y, 2));
    }

    // ── Bad spots: the obstacles the user put on the live map, on the little map ──

    /// <summary>Spots of the little map not gone into.</summary>
    private readonly List<Point> _badSpots = [];
    /// <summary>A bad spot's reach (pixels of the little map; ~4 m).</summary>
    internal const double BadReach = 6;
    /// <summary>The keys held this long and the place on the little map didn't change: stuck.</summary>
    internal static readonly TimeSpan MapStuckAfter = TimeSpan.FromMilliseconds(2500);
    /// <summary>In leaves this long: got out of there.</summary>
    internal static readonly TimeSpan LeafyMost = TimeSpan.FromSeconds(3);
    private (int X, int Y, TimeSpan At)? _movedFix;
    private TimeSpan? _keysHeldSince, _leafySince;
    /// <summary>Getting out of a bad spot: walked this way on the little map till then.</summary>
    private TimeSpan _outUntil;
    private (double X, double Y) _outWay;

    internal IReadOnlyList<Point> BadSpots => _badSpots;

    /// <summary>Mobs round the character (a third of the screen's height: seen caught by a mob crowd a little further
    /// off than a fifth), or a target's bar up (fighting): a catch there is the mobs', no obstacle.</summary>
    private bool Crowded(VisionView view)
    {
        var feet = Feet(view.State);
        return view.State.TargetHp is > 0 || view.Mobs.Any(m => Distance(m.Body, feet) <= view.State.Height * CrowdReach);
    }

    internal const double CrowdReach = 0.35;

    private volatile bool _forgetBadSpots;

    /// <summary>The bad spots forgotten (the user cleared them; done on the bot's own thread at its next look).</summary>
    public void ForgetBadSpots() => _forgetBadSpots = true;

    /// <summary>The obstacles the user put on the map, on the little map: kept off (all of them: the ones before are replaced).</summary>
    public void UseBadSpots(IEnumerable<Point> spots)
    {
        _badSpots.Clear();
        _badSpots.AddRange(spots.Distinct());
    }

    /// <summary>
    /// Stuck (the keys held, the little map's place still) or in leaves too long: the spot marked bad, the goal left,
    /// and walked out of there back the way it came (true: done this tick).
    /// </summary>
    private bool Caught(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions)
    {
        if (now < _outUntil && view.Map is { })
        {
            if (_attackHeld)
            {
                actions.Add(new KeyUpAction(p.Keys.Attack));
                _attackHeld = false;
            }
            Enter(BotPhase.Moving, now);
            if (HeadingKnown)
                SetMoves(MapWay(_outWay.X, _outWay.Y, p), actions);
            else
                SetMoves([p.Keys.MoveBack], actions);
            if (now + TimeSpan.FromMilliseconds(50) >= _outUntil)
                SetMoves([], actions);
            return true;
        }
        if (view.Map is not { } fix)
        {
            _movedFix = null;
            return false;
        }
        // The place moved (or no keys held): not stuck.
        if (_moves.Count == 0)
            _keysHeldSince = null;
        else
            _keysHeldSince ??= now;
        if (_movedFix is not { } moved || Math.Abs(fix.X - moved.X) + Math.Abs(fix.Y - moved.Y) >= 2 || _moves.Count == 0)
            _movedFix = (fix.X, fix.Y, now);
        _leafySince = view.Leafy && _moves.Count > 0 ? _leafySince ?? now : view.Leafy ? _leafySince : null;
        bool stuck = _keysHeldSince is { } held && now - held >= MapStuckAfter && _movedFix is { } m && now - m.At >= MapStuckAfter;
        bool leafy = _leafySince is { } leaves && now - leaves >= LeafyMost;
        // Leaves with mobs round the character (fighting at a bush's edge, the names seen, the place moving): not left
        // (2026-12-12: 32 times a day a fight dropped for "in a tree", the character at the bush's edge, every mob in
        // sight). Stuck there still is.
        if (leafy && !stuck && Crowded(view))
        {
            _leafySince = null;
            leafy = false;
        }
        if (!stuck && !leafy)
            return false;
        // Stuck with mobs round the character: they hold it (not a tree); not kept as a bad spot (seen: such spots in
        // the area's middle, every mob left for them: "yanda 10 tane mob beklerken 1 tane mobu kesmekle uğraşıyor").
        // Nothing marked: the obstacles are only the ones the user puts on the live map (the user: "bot kendi engel
        // uydurmasın; ben harita üzerinden düzenleme yapabileyim").
        bool crowded = Crowded(view);
        // Back the way it came: from here towards where it was a few looks ago (else towards the area's middle).
        (int X, int Y) back = _trail.Count > 0 ? _trail.Peek() : _home is Point hm ? (hm.X, hm.Y) : (fix.X, fix.Y + 10);
        double bx = back.X - fix.X, by = back.Y - fix.Y;
        if (Math.Abs(bx) + Math.Abs(by) < 2 && _home is Point home2)
            (bx, by) = (home2.X - fix.X, home2.Y - fix.Y);
        if (Math.Abs(bx) + Math.Abs(by) < 2)
            (bx, by) = (0, 10);
        _outWay = (bx, by);
        _outUntil = now + TimeSpan.FromMilliseconds(1800);
        _keysHeldSince = _leafySince = null;
        _movedFix = null;
        // What it went for there: left a while.
        if (_goal is Point g)
            _triedMobs.Add((g, now + TimeSpan.FromSeconds(30)));
        if (_lastItem is Point it)
            _leftItems.Add((it, now + TimeSpan.FromSeconds(60)));
        _goal = null;
        _lastItem = null;
        _mapGoal = null;
        Release(actions, p);
        if (leafy || !crowded)
            Stucks++;
        actions.Add(new NoteAction(!leafy && crowded
            ? "👁 Moblar arasında sıkıştı (küçük haritada yer değişmiyor); biraz geri çıkılıyor."
            : stuck
            ? "🌳 Takıldı (küçük haritada yer değişmiyor); geri çıkılıyor. Orası gerçekten engelse canlı haritada \"Engel düzenle\" ile işaretleyebilirsin."
            : "🌳 Ekran yapraklarla kaplı (ağacın içinde); oradan çıkılıyor. Orası gerçekten engelse canlı haritada \"Engel düzenle\" ile işaretleyebilirsin."));
        return true;
    }

    /// <summary>Where the character was the last few looks (to walk back out the way it came).</summary>
    private readonly Queue<(int X, int Y)> _trail = new();

    private void Trail(MapFix fix)
    {
        if (_trail.Count > 0 && _trail.Last() is var last && Math.Abs(last.X - fix.X) + Math.Abs(last.Y - fix.Y) < 3)
            return;
        _trail.Enqueue((fix.X, fix.Y));
        while (_trail.Count > 6)
            _trail.Dequeue();
    }

    /// <summary>A way on screen leads into a bad spot near (within ~15 m ahead).</summary>
    private bool TowardsBad(Point body, VisionView view)
    {
        if (_badSpots.Count == 0 || view.Map is not { } fix || !HeadingKnown)
            return false;
        // Where the mob stands known: only a bad spot on the way to it (not every one ahead: with a few in the area
        // most mobs were left).
        if (MobOnMap(body, view) is { } mob)
            return _badSpots.Any(b => Math.Sqrt(Math.Pow(b.X - mob.X, 2) + Math.Pow(b.Y - mob.Y, 2)) < BadReach * 0.6);
        // Not known where it stands: no mob left for a spot (seen: the spots in the area's middle left every mob).
        if (_mapPerScreen == null)
            return false;
        var me = Feet(view.State);
        var (mx, my) = ScreenToMap(body.X - me.X, body.Y - me.Y);
        double m = Math.Sqrt(mx * mx + my * my);
        if (m < 1)
            return false;
        (mx, my) = (mx / m, my / m);
        foreach (var b in _badSpots)
        {
            double bx = b.X - fix.X, by = b.Y - fix.Y, along = bx * mx + by * my;
            if (along <= 0 || along > 22)
                continue;
            if (Math.Abs(bx * my - by * mx) < BadReach)
                return true;
        }
        return false;
    }
}
