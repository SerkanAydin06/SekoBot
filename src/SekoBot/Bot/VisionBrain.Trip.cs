using SekoBot.Config;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: a way walked on the little map (to the seller and back), point by point. Mobs not hitting are let be
/// (no gathering, no leash back to the farm area meanwhile); one that hits with its bar showing is fought.
/// </summary>
internal sealed partial class VisionBrain
{
    private List<Point>? _trip;
    private int _tripAt;
    /// <summary>The way is a route the user taught: kept to, its bends not cut (the user, 2026-12-14: "önüne mob
    /// çıkmadığı sürece bu rotadan ayrılmaması lazım").</summary>
    private bool _tripStrict;
    /// <summary>The point of the way walked to now (tests).</summary>
    internal int TripPoint => _tripAt;
    private TimeSpan _tripSince, _tripMapSeen;
    private string _tripTo = "";
    /// <summary>Where the little map last put the character moving on the trip, and when.</summary>
    private (int X, int Y, TimeSpan At)? _tripMoved;
    /// <summary>Walking on a trip, the little map's place unchanged this long: stuck (backed off a step).</summary>
    internal static readonly TimeSpan TripStuckAfter = TimeSpan.FromSeconds(4);
    /// <summary>Stuck on a trip: walked sideways this long (after the step back) to go round what is in the way.</summary>
    internal static readonly TimeSpan TripDetour = TimeSpan.FromMilliseconds(1500);
    private TimeSpan _detourUntil;
    private (double X, double Y) _detourWay;
    private int _detourSide = 1;
    /// <summary>A point counts as reached this near (little map pixels).</summary>
    internal const double TripNear = 6;
    /// <summary>A trip given up after this long, or with the little map not read this long.</summary>
    internal static readonly TimeSpan TripMost = TimeSpan.FromMinutes(8), TripBlindMost = TimeSpan.FromSeconds(30);

    /// <summary>Walking on a trip this long without getting nearer the end: given up (the way found again).</summary>
    internal static readonly TimeSpan TripNoGain = TimeSpan.FromMinutes(2);
    /// <summary>Nearer by at least this (little map pixels) counts as getting on.</summary>
    internal const double TripGain = 4;
    /// <summary>Where the trip stands written to the log this often (to see why one doesn't get there).</summary>
    internal static readonly TimeSpan TripTell = TimeSpan.FromSeconds(30);
    private double _tripBest;
    private TimeSpan _tripBestAt, _tripToldAt;
    private double? _tripToldLeft;

    public bool Tripping => _trip != null;
    /// <summary>The last trip given up for not getting nearer (the way to be found again from where it is).</summary>
    public bool TripStalled { get; private set; }
    public bool TripDone { get; private set; }
    public bool TripFailed { get; private set; }
    /// <summary>On a trip and walking this tick (not fighting).</summary>
    public bool TripWalking { get; private set; }

    /// <summary>The trip given up (nothing done or failed).</summary>
    public void StopTrip()
    {
        _trip = null;
        TripDone = TripFailed = TripWalking = TripStalled = false;
    }

    /// <summary>The same way, its points put right (the place found again): walked on from where it was.</summary>
    public void UpdateTrip(IReadOnlyList<Point> path)
    {
        if (_trip != null && path.Count == _trip.Count)
            _trip = [.. path];
    }

    /// <summary>A way to walk (points on the farm area's little map).</summary>
    public void StartTrip(IReadOnlyList<Point> path, string to, bool strict = false)
    {
        _tripStrict = strict;
        TripDone = TripFailed = TripStalled = false;
        if (path.Count == 0)
        {
            TripFailed = true;
            _trip = null;
            return;
        }
        _trip = [.. path];
        _tripAt = -1;
        _tripSince = TimeSpan.MinValue;
        _tripTo = to;
        _tripMoved = null;
        _detourUntil = TimeSpan.Zero;
        _returning = false;
        _pull = PullState.Off;
        _lastItem = null;
        _goal = null;
    }

    /// <summary>The points from <paramref name="from"/> up to <paramref name="to"/> (not it) all near the line from the
    /// character to point <paramref name="to"/>.</summary>
    private static bool OnLine(MapFix fix, List<Point> path, int from, int to)
    {
        double ax = fix.X, ay = fix.Y, bx = path[to].X, by = path[to].Y;
        double len2 = (bx - ax) * (bx - ax) + (by - ay) * (by - ay);
        for (int k = from; k < to; k++)
        {
            double t = len2 == 0 ? 0 : Math.Clamp(((path[k].X - ax) * (bx - ax) + (path[k].Y - ay) * (by - ay)) / len2, 0, 1);
            double dx = ax + t * (bx - ax) - path[k].X, dy = ay + t * (by - ay) - path[k].Y;
            if (Math.Sqrt(dx * dx + dy * dy) > TripNear)
                return false;
        }
        return true;
    }

    private void EndTrip(List<BotAction> actions, BotProfile p, bool done, string note)
    {
        _trip = null;
        TripWalking = false;
        TripDone = done;
        TripFailed = !done;
        Release(actions, p);
        actions.Add(new NoteAction(note));
    }

    /// <summary>On a trip: walked on (true: done this tick).</summary>
    private bool Trip(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions, bool hit)
    {
        if (_trip is not { } path)
            return false;
        if (_tripSince == TimeSpan.MinValue)
        {
            _tripSince = _tripMapSeen = _tripBestAt = _tripToldAt = now;
            _tripBest = double.MaxValue;
            _tripToldLeft = null;
            actions.Add(new NoteAction($"🚶 {char.ToUpper(_tripTo[0])}{_tripTo[1..]} gidiliyor (kayıtlı yoldan)."));
        }
        if (now - _tripSince > TripMost)
        {
            EndTrip(actions, p, false, $"🚶 {_tripTo} {TripMost.TotalMinutes:0} dakikada varılamadı; vazgeçildi.");
            return true;
        }
        // A mob hitting, its bar showing: fought first.
        TripWalking = false;
        if (hit && view.State.HasTarget)
        {
            _tripMoved = null;
            // A fight isn't walking: the two minutes to get nearer counted from its end.
            _tripBestAt = now;
            return false;
        }
        if (view.Map is not { } fix)
        {
            _tripMoved = null;
            Release(actions, p);
            if (now - _tripMapSeen > TripBlindMost)
                EndTrip(actions, p, false, $"🚶 {_tripTo} giderken küçük harita {TripBlindMost.TotalSeconds:0} saniye okunamadı; vazgeçildi.");
            return true;
        }
        _tripMapSeen = now;
        static double Far(MapFix f, Point q) => Math.Sqrt(Math.Pow(q.X - f.X, 2) + Math.Pow(q.Y - f.Y, 2));
        // The first look: started from the point nearest (the bot may be part way already).
        if (_tripAt < 0)
        {
            _tripAt = 0;
            for (int i = 1; i < path.Count; i++)
                if (Far(fix, path[i]) < Far(fix, path[_tripAt]))
                    _tripAt = i;
        }
        // Reached points passed; a later point already nearer than the next one: jumped to.
        // The last point (the seller, the place the trip began) reached as near as the others (~4 m: the user "daha
        // çok yaklaşmalı npc ye").
        while (_tripAt < path.Count && Far(fix, path[_tripAt]) < TripNear)
            _tripAt++;
        // On a taught route only when the points skipped lie on the straight line there (no bend cut short).
        for (int i = _tripAt + 1; i < Math.Min(path.Count, _tripAt + 6); i++)
            if (Far(fix, path[i]) < Far(fix, path[_tripAt]) && (!_tripStrict || OnLine(fix, path, _tripAt, i)))
                _tripAt = i;
        if (_tripAt >= path.Count)
        {
            EndTrip(actions, p, true, $"🚶 {char.ToUpper(_tripTo[0])}{_tripTo[1..]} varıldı.");
            return true;
        }
        var goal = path[_tripAt];
        // How far is left along the way: nearer told, the walk watched (2026-12-09: 2 hours walking 8 minutes at a time
        // without getting anywhere, nothing told).
        double left = Far(fix, goal);
        for (int i = _tripAt + 1; i < path.Count; i++)
            left += Math.Sqrt(Math.Pow(path[i].X - path[i - 1].X, 2) + Math.Pow(path[i].Y - path[i - 1].Y, 2));
        if (left < _tripBest - TripGain)
            (_tripBest, _tripBestAt) = (left, now);
        double perMetre = Math.Max(0.01, MinimapTracker.PixelsPerMetre(view.State.Height));
        if (now - _tripToldAt >= TripTell)
        {
            _tripToldAt = now;
            string gain = _tripToldLeft is double was ? $" · son {TripTell.TotalSeconds:0} sn'de {(was - left) / perMetre:0} m yaklaşıldı" : "";
            actions.Add(new NoteAction($"🚶 Yol: {_tripTo} kalan ≈ {left / perMetre:0} m{gain} · {_tripAt + 1}/{path.Count}. noktaya "
                + $"{Far(fix, goal) / perMetre:0} m · küçük haritada ({fix.X}, {fix.Y}) → ({goal.X}, {goal.Y}) · yön {(HeadingKnown ? $"{_heading * 180 / Math.PI:0}°" : "bilinmiyor")}."));
            _tripToldLeft = left;
        }
        if (now - _tripBestAt >= TripNoGain)
        {
            // Walking but not getting nearer: which way the keys walk learnt again, the way found again from here.
            CameraTurned(now);
            EndTrip(actions, p, false, $"🚶 {_tripTo} {TripNoGain.TotalMinutes:0} dakikadır yaklaşılmıyor (kalan ≈ {left / perMetre:0} m); "
                + "yön yeniden öğrenilecek, yol buradan yeniden bulunacak.");
            TripStalled = true;
            return true;
        }
        // Going round something in the way (a mob, a player, a cart…): sideways a moment, then on.
        if (now < _detourUntil)
        {
            TripWalking = true;
            Enter(BotPhase.Moving, now);
            SetMoves(MapWay(_detourWay.X, _detourWay.Y, p), actions);
            _tripMoved = null;
            return true;
        }
        if (_tripMoved is not { } moved || Math.Abs(fix.X - moved.X) + Math.Abs(fix.Y - moved.Y) >= 2 || _moves.Count == 0)
            _tripMoved = (fix.X, fix.Y, now);
        else if (now - moved.At >= TripStuckAfter)
        {
            _tripMoved = null;
            Release(actions, p);
            // Stuck right by the end (the seller stands in the way of its own spot): there.
            if (_tripAt == path.Count - 1 && Far(fix, goal) < 2 * TripNear)
            {
                EndTrip(actions, p, true, $"🚶 {char.ToUpper(_tripTo[0])}{_tripTo[1..]} varıldı.");
                return true;
            }
            // Not moving on the little map though walking (something in the way): a step back, then round it sideways,
            // the other side the next time.
            double gx = goal.X - fix.X, gy = goal.Y - fix.Y;
            _detourSide = -_detourSide;
            if (HeadingKnown && Math.Abs(gx) + Math.Abs(gy) > 0)
            {
                _detourWay = (-gy * _detourSide, gx * _detourSide);
                _detourUntil = now + TimeSpan.FromMilliseconds(700) + TripDetour;
                actions.Add(new NoteAction($"👁 Takıldı: {_tripTo} giderken önünde bir şey var; geri çekilip {(_detourSide > 0 ? "sağdan" : "soldan")} dolaşılıyor."));
            }
            else
                actions.Add(new NoteAction($"👁 Takıldı: {_tripTo} giderken küçük haritada ilerlenmiyor; bir adım geri çekilip yeniden deneniyor."));
            Stucks++;
            actions.Add(new KeyHoldAction(p.Keys.MoveBack, 700));
            return true;
        }
        TripWalking = true;
        Enter(BotPhase.Moving, now);
        WalkMap(goal.X - fix.X, goal.Y - fix.Y, view, now, p, actions, $"{_tripTo} giderken yürüyemiyor");
        return true;
    }
}
