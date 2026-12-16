using SekoBot.Capture;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: the way of a trip, from what is known best first (the user, 2026-12-14: "bot belli ki kendi bulamayacak
/// yolu … hem oyuncu kendi yürüyerek öğretebilsin hem haritadan çizebilsin isterse de ısı haritasından kendi bulsun"):
/// a route the user taught (<see cref="VisionRoutes"/>), else the trail the bot itself walked before without getting
/// caught (<see cref="VisionHeat.Route"/>), else the roads read off the M map. A route is taught by walking it by hand
/// while the bot is stopped (the place followed on the M map and the little map), or drawn on the live map. The way the
/// bot would take to the seller is shown on the live map at all times.
/// </summary>
internal sealed partial class BotEngine
{
    /// <summary>
    /// The way from <paramref name="from"/> to <paramref name="to"/> (world units) and where it came from (in words): a
    /// taught route, else the heat map's trail, else the roads. The stretch from the character to a route (or a trail)
    /// goes round the mountains and <paramref name="slow"/>. Null: no way at all.
    /// </summary>
    internal static (RoadMap.Across Way, string Source)? PlanWay(string map, RoadMap roads, (double X, double Y) from, (double X, double Y) to,
        double endReach, IReadOnlyList<(double X, double Y, double R)>? slow, VisionHeat? heat = null)
    {
        if (VisionRoutes.WayAlong(VisionRoutes.On(map), from, to, endReach) is { } taught)
            return (Joined(roads, from, taught.Corners, slow), $"öğretilen rotadan ({taught.Name})");
        var road = roads.TripWay(from, to, slow);
        // The bot's own trail: never through a mountain, the water or an obstacle; not when much longer than the roads'
        // (it wandered there before).
        bool Blocked(double x, double y) => roads.Mountain(x, y)
            || slow != null && slow.Any(s => Math.Pow(s.X - x, 2) + Math.Pow(s.Y - y, 2) < s.R * s.R);
        if ((heat ?? VisionHeat.Shared).Route(map, from, to, endReach, Blocked) is { } trail
            && Joined(roads, from, trail, slow) is var walked && (road == null || walked.Metres <= road.Metres * HeatLongest))
            return (walked, "ısı haritasından (botun daha önce takılmadan geçtiği yerlerden)");
        return road is { } r ? (r, "yollardan") : null;
    }

    /// <summary>The heat map's trail taken only up to this many times the roads' way.</summary>
    internal const double HeatLongest = 1.3;

    /// <summary>A line of corners walked from <paramref name="from"/>: onto its first corner round what stands between when far.</summary>
    private static RoadMap.Across Joined(RoadMap roads, (double X, double Y) from, List<(double X, double Y)> corners, IReadOnlyList<(double X, double Y, double R)>? slow)
    {
        var all = new List<(double X, double Y)>();
        var first = corners[0];
        if (Math.Sqrt(Math.Pow(first.X - from.X, 2) + Math.Pow(first.Y - from.Y, 2)) > 1500 && roads.WayAcross(from, first, slow) is { } onto)
            all.AddRange(onto.Corners.Take(onto.Corners.Count - 1));
        all.AddRange(corners);
        return roads.Measured(from, all);
    }

    /// <summary>How near the end of a trip a route or a trail must come (world units): the seller 25 m; the farm area its
    /// limit and 10 m.</summary>
    private double EndReach(bool toSeller) => toSeller ? 2500 : Math.Max(2500, (Profile.LeashMeters + 10) * 100);

    // ── The way to the seller shown on the live map (not only on a trip) ──

    private (string Map, (double X, double Y) From, List<(double X, double Y)> Corners, string Source)? _planned;
    private TimeSpan _plannedAt = TimeSpan.FromDays(-1);
    private (string Map, int X, int Y, int Routes) _plannedKey;
    private int _planning;

    /// <summary>The way the bot would take to the seller from where it is now (found again every few seconds); null: not known.</summary>
    internal (string Map, (double X, double Y) From, List<(double X, double Y)> Corners, string Source)? PlannedWay()
    {
        var now = _clock.Elapsed;
        if (now - _plannedAt < TimeSpan.FromSeconds(4))
            return _planned;
        _plannedAt = now;
        // Where the character is: sure (by the M map), else by the little map put on the map (the last M map look / the farm area).
        (string Map, double X, double Y)? here = WorldNow(_mapHeight);
        if (here == null && _mapTracker.Known && MapPlacing(_mapHeight) is { } placing)
        {
            var w = placing.World(_mapTracker.X, _mapTracker.Y);
            here = (placing.Map, w.X, w.Y);
        }
        if (here is not { } at || at.Map.Length == 0 || _terrain.RoadsOf(at.Map) is not { } roads || Seller(at.Map, (at.X, at.Y)) is not { } seller)
            return _planned = null;
        // The same place (to 5 m), the same routes: the way found before kept. Found again aside (the screen not held up).
        var key = (at.Map, (int)(at.X / 500), (int)(at.Y / 500), VisionRoutes.Version);
        if (_planned != null && key == _plannedKey || Interlocked.CompareExchange(ref _planning, 1, 0) != 0)
            return _planned;
        _plannedKey = key;
        double endReach = EndReach(true);
        Task.Run(() =>
        {
            try
            {
                var slow = VisionObstacles.On(at.Map).Where(s => s.Sure).SelectMany(s => s.Discs(VisionObstacles.Reach)).ToList();
                _planned = PlanWay(at.Map, roads, (at.X, at.Y), seller, endReach, slow) is { } plan ? (at.Map, (at.X, at.Y), plan.Way.Corners, plan.Source) : null;
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException or IndexOutOfRangeException) { _planned = null; }
            finally { Volatile.Write(ref _planning, 0); }
        });
        return _planned;
    }

    /// <summary>The market NPC nearest on a map (for the live map while the bot is stopped).</summary>
    internal static (double X, double Y)? SellerOn(string map, (double X, double Y) from) => Seller(map, from);

    // ── A route walked by hand (the bot stopped) ──

    private List<(double X, double Y)>? _recording;
    private readonly object _recGate = new();
    private string? _recMap;
    private BigFix? _recFix;
    private TimeSpan _recLookAt;
    private (double X, double Y)? _recLast;

    /// <summary>A route is being walked and kept.</summary>
    public bool RecordingRoute => _recording != null;
    /// <summary>What the recording does now, in words (the live map shows it).</summary>
    public string RouteRecordText { get; private set; } = "";

    /// <summary>The route walked from here on kept (the bot should be stopped: the user walks).</summary>
    public void StartRouteRecording()
    {
        _recording = [];
        (_recMap, _recFix, _recLast) = (null, null, null);
        RouteRecordText = Profile.ScreenPlay ? "Kayıt başladı: önce oyunda M haritasını aç (M tuşu), sonra yürümeye başla. Harita açık kalabilir."
            : "Kayıt başladı: oyunda yürümeye başla, bitince \"Kaydı bitir\".";
        _log("🚶 Rota kaydı başladı: karakteri satıcıya (ya da farm alanına) kendin yürüt; bitince \"Kaydı bitir\".");
    }

    /// <summary>The walking route ended: kept (true) when long enough, else dropped. The words for the user.</summary>
    public (bool Kept, string Text) StopRouteRecording(bool keep)
    {
        List<(double X, double Y)>? points;
        lock (_recGate)
        {
            points = _recording is { } r ? [.. r] : null;
            _recording = null;
        }
        var map = _recMap;
        RouteRecordText = "";
        if (!keep || points == null)
            return (false, "Rota kaydı iptal edildi.");
        double metres = VisionRoutes.Length(points) / 100;
        if (map == null || points.Count < 2 || metres < 10)
            return (false, map == null ? "Rota kaydedilemedi: yer hiç bulunamadı (M haritası açılmadı)." : $"Rota kaydedilemedi: çok kısa ({metres:0} m).");
        var route = VisionRoutes.Add(map, points, "yürüyerek");
        string text = $"🚶 Rota kaydedildi: {route.Name}, {metres:0} m ({route.Points.Count} köşe). Bot satışa giderken ve dönerken bundan sonra bu rotayı kullanacak.";
        _log(text);
        return (true, text);
    }

    /// <summary>While a route is walked: where the character is (the open M map's arrow, the little map's walk since) kept.</summary>
    private void RouteRecordTick(Frame frame, TimeSpan now)
    {
        if (_recording is not { } points || now - _recLookAt < TimeSpan.FromMilliseconds(500))
            return;
        _recLookAt = now;
        double perUnit = Math.Max(0.0001, MinimapTracker.PixelsPerMetre(frame.Height) / 100);
        (double X, double Y)? here = null;
        if (ScreenBigMap.Find(frame) is { } seen && ScreenBigMap.Arrow(frame, seen.Picture) is { } arrow
            && (_recMap ?? WhichMap(frame, seen.Picture)) is { } map && _terrain.RoadsOf(map) is { } roads)
        {
            _recMap = map;
            double x = roads.StartX + (arrow.X - seen.Picture.Left) / seen.Picture.Width * roads.Columns * RoadMap.Cell;
            double y = roads.StartY + (arrow.Y - seen.Picture.Top) / seen.Picture.Height * roads.Rows * RoadMap.Cell;
            here = (x, y);
            if (_mapTracker.Known)
                _recFix = new BigFix(map, x, y, _mapTracker.X, _mapTracker.Y);
        }
        else if (_recFix is { } fix && _mapTracker.Known)
            here = (fix.X + (_mapTracker.X - fix.MapX) / perUnit, fix.Y + (_mapTracker.Y - fix.MapY) / perUnit);
        if (here is not { } p)
        {
            RouteRecordText = _recMap == null ? "Yer bulunamıyor: M haritasını aç (M tuşu); harita açılınca kayıt başlar."
                : "Yer bulunamıyor: küçük harita görünmüyor ya da M haritası kapalı; M haritasını aç.";
            return;
        }
        KeepRoutePoint(points, p);
    }

    /// <summary>BELLEK mode: the walked route kept from the character's place in the game's memory (no M map needed).</summary>
    private void RouteRecordWorld(SekoBot.Memory.WorldSnapshot world, TimeSpan now)
    {
        if (_recording is not { } points || now - _recLookAt < TimeSpan.FromMilliseconds(250) || world.MapName.Length == 0)
            return;
        _recLookAt = now;
        _recMap ??= world.MapName;
        if (_recMap == world.MapName)
            KeepRoutePoint(points, (world.Player.X, world.Player.Y));
    }

    private void KeepRoutePoint(List<(double X, double Y)> points, (double X, double Y) p)
    {
        if (_recLast is { } last)
        {
            double d = Math.Sqrt(Math.Pow(p.X - last.X, 2) + Math.Pow(p.Y - last.Y, 2));
            // A jump too far for half a second (a misread): not kept.
            if (d > 3000)
                return;
            if (d < 150)
            {
                RouteRecordText = $"Kaydediliyor · {VisionRoutes.Length(points) / 100:0} m · yürümeye devam et, bitince \"Kaydı bitir\".";
                return;
            }
        }
        lock (_recGate)
            points.Add(p);
        _recLast = p;
        RouteRecordText = $"Kaydediliyor · {VisionRoutes.Length(points) / 100:0} m · yürümeye devam et, bitince \"Kaydı bitir\".";
    }

    /// <summary>The route being walked (world units; empty: none).</summary>
    internal IReadOnlyList<(double X, double Y)> RecordedSoFar
    {
        get
        {
            lock (_recGate)
                return _recording is { } r ? [.. r] : [];
        }
    }
    /// <summary>The map the route is being walked on (null: not known yet).</summary>
    internal string? RecordedMap => _recMap;
}
