using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Memory;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: selling at the market NPC (never memory). Where the character is comes from the game's M map: opened
/// and left open on the way (the user: "satıcıya giderken kapatıp açmasına gerek yok sürekli açık kalsın"), the orange
/// arrow found on its picture (<see cref="ScreenBigMap"/>), the map told by its picture (the ones kept before,
/// haritalar\[map].yollar.png). With the roads and the market NPC's place kept from before (the user: "tüm yolları
/// bellekte yaptığımız zaman bulmuştuk"), the way there is found along the roads and walked (the little map's slide,
/// put right by the arrow twice a second). At the seller the M map is closed, the items the bot picked and judged to go
/// sold (<see cref="VisionSell"/>), the windows closed, the M map opened again and the way walked back.
/// </summary>
internal sealed partial class BotEngine
{
    /// <summary>A trip to the seller: going, selling, coming back.</summary>
    internal enum SellTrip { None, Going, Selling, Ready, Back }
    private SellTrip _sellTrip;
    private VisionSell? _sell;
    private TimeSpan _sellNext = TimeSpan.FromDays(-1);
    /// <summary>A trip that failed: not tried again this long (the items thrown meanwhile as before).</summary>
    private static readonly TimeSpan SellAgainAfter = TimeSpan.FromMinutes(20);
    /// <summary>A trip for potions given up on the way out: tried again after this.</summary>
    private static readonly TimeSpan PotionTripRetry = TimeSpan.FromMinutes(2);
    /// <summary>
    /// The camera on the way (the user: from the bird's-eye view it catches on something inside the town): tilted down
    /// towards the ground with T held on the way there and back, put back over the character with G held at the seller
    /// and back at the farm area. Low: tilted down now; the brain waits until the key is let go.
    /// </summary>
    private bool _cameraLow;
    /// <summary>How long T is held on the way (ms).</summary>
    internal const int CameraDownMs = 500;
    private TimeSpan _cameraWaitUntil;

    private void Camera(TimeSpan now, bool down)
    {
        // Not tilted down any more (the user, 2026-12-09: "kamerayı biraz indiriyorduk ya onu iptal edelim artık normal
        // kuşbakışında kalsın"): the bird's-eye view kept all the way.
        if (down)
            return;
        if (_cameraLow == down)
            return;
        _cameraLow = down;
        var p = Profile;
        // Down only a little (the user: all the way down it catches on things too): T held half a second.
        int hold = down ? CameraDownMs : p.CameraSetupHoldMs;
        _cameraWaitUntil = now + TimeSpan.FromMilliseconds(hold + 300);
        _log(down ? $"📷 Yolda kamera takılmasın diye biraz aşağı indiriliyor (T {hold / 1000.0:0.#} sn basılı)."
                  : "📷 Kamera yeniden kuş bakışına alınıyor (G basılı).");
        Enqueue([new KeyHoldAction(down ? p.Keys.CameraDown : p.Keys.CameraTop, hold)]);
    }

    /// <summary>Before going back: the windows still open closed one at a time (the user: "farma dönmeye hazır mı diye
    /// açık ekran var mı diye baksın").</summary>
    private TimeSpan _readyNext;
    private int _readyTries;
    private const int ReadyTriesMost = 6;

    /// <summary>This trip sells the bot's items (else only the potions are bought).</summary>
    private bool _tripSells = true;

    /// <summary>The user asked for a trip now.</summary>
    private volatile bool _sellNow;
    private double? _sellHp;

    /// <summary>The M map: being opened (the key pressed), open (read on the way), being closed.</summary>
    private enum MapLook { None, Opening, Open, Closing }
    /// <summary>The trip to the seller is for the potions alone (the status line says so).</summary>
    private bool _tripForPotions;
    private MapLook _mapLook;
    private TimeSpan _mapLookSince, _mapReadNext, _mapGoodAt;
    private int _mapOpenTries;
    /// <summary>The M map read this often while open; given up when no place was found from it this long.</summary>
    private static readonly TimeSpan MapReadEvery = TimeSpan.FromMilliseconds(500), MapShows = TimeSpan.FromMilliseconds(2500),
        MapLostMost = TimeSpan.FromSeconds(25);
    /// <summary>The open M map not seen this long before taken as closed (a pointer or a name over its title for a moment:
    /// the key pressed then would close the map still open).</summary>
    private static readonly TimeSpan MapGone = TimeSpan.FromMilliseconds(1500);
    private TimeSpan? _mapMissSince;
    private bool _mapMissShot;
    /// <summary>The open M map's window (mobs and items read inside it are none).</summary>
    private Rectangle? _bigMapArea;

    /// <summary>Where the M map last put the character: the map, its place (world units), the little map's place then.</summary>
    private sealed record BigFix(string Map, double X, double Y, int MapX, int MapY);
    private BigFix? _bigFix;
    /// <summary>The M map look the little map's place is checked against (walked on by the M map, still on the little map).</summary>
    private BigFix? _trackAnchor;

    /// <summary>Walked this far by the M map (m): the little map's place checked against it.</summary>
    internal const double FrozenWalk = 10;

    /// <summary>
    /// Walked <see cref="FrozenWalk"/>+ m by the M map's arrow (world units) since <paramref name="anchor"/>, the little map's
    /// place moved less than a fifth of it: frozen; where it should be (its pixels) by the M map. Null: not frozen.
    /// </summary>
    internal static (int X, int Y)? Frozen((double X, double Y, int MapX, int MapY) anchor, double x, double y, int mapX, int mapY, int height)
    {
        double walked = Math.Sqrt(Math.Pow(x - anchor.X, 2) + Math.Pow(y - anchor.Y, 2)) / 100;
        if (walked < FrozenWalk)
            return null;
        double perMetre = Math.Max(0.01, MinimapTracker.PixelsPerMetre(height));
        double tracked = Math.Sqrt(Math.Pow(mapX - anchor.MapX, 2) + Math.Pow(mapY - anchor.MapY, 2)) / perMetre;
        if (tracked >= walked / 5)
            return null;
        double perUnit = perMetre / 100;
        return (anchor.MapX + (int)Math.Round((x - anchor.X) * perUnit), anchor.MapY + (int)Math.Round((y - anchor.Y) * perUnit));
    }
    /// <summary>The trip's way (world units) and where it began (to come back to).</summary>
    private List<(double X, double Y)>? _tripWorld;
    private (double X, double Y)? _tripFrom;
    private string? _tripMap;
    /// <summary>The map wasn't known / no seller kept: the trip can't be made.</summary>
    private string? _tripCant;
    /// <summary>The M map not told this long: the trip given up.</summary>
    internal static readonly TimeSpan MapUnknownMost = TimeSpan.FromSeconds(4);
    private TimeSpan? _mapUnknownSince;
    /// <summary>The way back to the farm area failed: looked for again from where the character is now this many times
    /// before the trip is given up (it may have got caught at one spot of it).</summary>
    private const int BackRetries = 2;
    private int _backTries, _goTries, _shopTries;
    /// <summary>The seller's shop not opened: clicked again this many more times (a minute apart at most) before going back.</summary>
    private const int ShopTriesMost = 2;
    /// <summary>The shop never opened and a potion still short: the trip tried again this soon (not 20 minutes: seen
    /// 2026-12-09 the bot went back with 48 potions, they ran out, it died three times in four minutes).</summary>
    private static readonly TimeSpan PotionTripAgain = TimeSpan.FromMinutes(3);
    /// <summary>
    /// A trip back to the farm area alone (no selling): the character out of the area and walking straight back for this
    /// long without getting there (caught in trees: once 5 hours by a town, no mob in sight). Tried again this often;
    /// the user told once when it keeps failing.
    /// </summary>
    private bool _homeTrip;
    private string? _homeMap;
    private TimeSpan _homeTripNext;
    private int _homeTripFails;
    private bool _homeToldStuck;
    private static readonly TimeSpan HomeTripAfter = TimeSpan.FromSeconds(90), HomeTripEvery = TimeSpan.FromMinutes(5);
    private const int HomeFailsTold = 3;
    /// <summary>Further than this (metres) from the area's middle: back by the road at once.</summary>
    private const double FarOut = 40;
    /// <summary>The M map at the start: this far from the farm area (m), then (gone back by the road at once).</summary>
    private (double Metres, TimeSpan At)? _farAtStart;

    /// <summary>This far from the farm area's middle (m): gone back by the road at once.</summary>
    internal static bool FarFromArea(double metres, double leash) => metres > Math.Max(FarOut, 2 * leash);

    /// <summary>The side panel's button: a trip to the seller now (the bot running).</summary>
    public string SellTripNow()
    {
        if (!BotRunning || !Profile.ScreenPlay)
            return "💰 Satışa gitmek için önce botu görüntü modunda başlat.";
        if (_sellTrip != SellTrip.None)
            return "💰 Zaten satıcıya gidiliyor.";
        _sellNow = true;
        _sellNext = TimeSpan.Zero;
        return "💰 Sakin bir anda satıcıya gidilecek.";
    }

    /// <summary>Fewer free slots than this left even after the throw-items are thrown: nothing thrown, all sold instead
    /// (the user: "çantadakileri attıktan sonra bile 10 dan az yeri kalacak ise bu sefer hiç atmayıp direk satıcıya gidecek").</summary>
    internal const int SellBelowFree = 10;

    /// <summary>The bag filling and too little room even after throwing, or the potions low: off to the seller (true:
    /// the trip started). Everything the bot picked up is sold there, potions bought if short.</summary>
    private bool StartSellTripIfDue(TimeSpan now, VisionBrain brain, bool few)
    {
        if (_sellTrip != SellTrip.None || now < _sellNext)
            return false;
        string? potionsWhy = _sellNow ? null : PotionTripWhy(now);
        if (!_sellNow && potionsWhy == null)
            return false;
        // Nothing kept to find the way with: the items thrown as before.
        if (!Directory.Exists(_terrain.Folder) || Directory.GetFiles(_terrain.Folder, "*.yollar.png").Length == 0)
            return false;
        bool asked = _sellNow && !_sellForBag, forBag = _sellForBag;
        // Sold at the seller only with "Satıcıya sat" on (or the user's own "Satışa şimdi git").
        _tripSells = _sellNow || Profile.SellToNpc;
        _sellNow = _sellForBag = false;
        _tripForPotions = potionsWhy != null && !forBag && !asked;
        _sellTrip = SellTrip.Going;
        _homeTrip = false;
        _backTries = _goTries = _shopTries = 0;
        _sellNext = now + SellAgainAfter;
        _tripWorld = null;
        _tripFrom = null;
        _tripMap = null;
        _tripCant = null;
        _mapUnknownSince = null;
        _mapMissShot = false;
        brain.StopTrip();
        var release = new List<BotAction>();
        brain.Pause(release);
        Enqueue(release);
        _log(asked ? "💰 Satıcıya gidiliyor; yer M haritasından bulunuyor."
             : forBag ? $"💰 Botun topladığı {_bagMap.BotCount} yerlik eşyanın hepsi satılmak üzere satıcıya gidiliyor (yer M haritasından bulunuyor)."
             : potionsWhy != null ? $"🧪 {potionsWhy}; satıcıdan almak için gidiliyor" + (_bagMap.BotCount > 0 ? $" (botun topladığı {_bagMap.BotCount} yerlik eşya da satılacak)." : ".")
             : "💰 Satıcıya gidiliyor.");
        Camera(now, down: true);
        ClearThenMap(now);
        return true;
    }

    /// <summary>
    /// Out of the farm area and walking straight back this long without getting there: the way back found on the M map
    /// and walked by the roads (true: the trip started).
    /// </summary>
    private bool StartHomeTripIfDue(TimeSpan now, VisionBrain brain)
    {
        // Seen far off on the M map at the start: kept a minute (the start's steps over first).
        if (_farAtStart is { At: var at } && now - at > TimeSpan.FromMinutes(1))
            _farAtStart = null;
        var startFar = brain.Starting == VisionBrain.StartStep.Done ? _farAtStart : null;
        if (_sellTrip != SellTrip.None || _bag?.Active == true || brain.Dead || now < _homeTripNext
            || (brain.ReturningSince ?? (startFar != null ? now : null)) is not { } since
            || !SellRoadsKnown() || FarmPlaceNow() is not { } farm)
            return false;
        // Far out (the user: off the road the ground is rough; back to the area by the road whatever happens): at once;
        // just over the edge: walked straight back first, by the road when that doesn't get there.
        double away = brain.Seen is { Me: { } me, Home: { } home } seen && seen.Height > 0
            ? Math.Sqrt(Math.Pow(me.X - home.X, 2) + Math.Pow(me.Y - home.Y, 2)) / MinimapTracker.PixelsPerMetre(seen.Height) : 0;
        if (startFar is { Metres: var mapAway } && brain.ReturningSince == null)
            away = mapAway;
        _farAtStart = null;
        bool far = FarFromArea(away, Profile.LeashMeters);
        if (!far && now - since < HomeTripAfter)
            return false;
        _homeTripNext = now + HomeTripEvery;
        _sellTrip = SellTrip.Back;
        _homeTrip = true;
        _homeMap = farm.Map;
        _backTries = 0;
        _tripWorld = null;
        _tripFrom = (farm.X, farm.Y);
        _tripMap = null;
        _tripCant = null;
        _mapUnknownSince = null;
        _mapMissShot = false;
        brain.StopTrip();
        var release = new List<BotAction>();
        brain.Pause(release);
        Enqueue(release);
        _log(far ? $"🧭 Farm alanından {away:0} m uzakta; en yakın yola çıkılıp yoldan dönülüyor (yol M haritasından bulunuyor)."
                 : $"🧭 Farm alanına {(now - since).TotalSeconds:0} sn'dir düz yürüyerek dönülemedi; yoldan dönülüyor (yol M haritasından bulunuyor).");
        Camera(now, down: true);
        OpenMap(now);
        return true;
    }

    private void Enqueue(List<BotAction> actions)
    {
        lock (_botGate)
            if (_input != null)
                foreach (var action in actions)
                    _input.Enqueue(action);
    }

    /// <summary>
    /// Before the M map is opened for a trip: the windows still open (the inventory of the bag look just before) closed one
    /// at a time. 2026-12-13 18:06: the trip began 2 s after the bag look, the inventory stayed open behind the M map over the
    /// little map's lower part; the place on the little map stood still 13 minutes while the character walked, the bot took
    /// itself for stuck and gave the trip up.
    /// </summary>
    private void ClearThenMap(TimeSpan now)
    {
        _tripClearUntil = now + TripClearMost;
        _tripClearNext = now;
        _tripClearQuiet = 0;
    }
    private TimeSpan? _tripClearUntil;
    private TimeSpan _tripClearNext;
    private int _tripClearQuiet;
    private static readonly TimeSpan TripClearMost = TimeSpan.FromSeconds(6);

    /// <summary>The windows closed before a trip's M map (the M map itself left to the trip).</summary>
    internal static List<(string Name, BotAction Close)> TripWindows(Frame frame, bool blurred, KeyBindings keys) =>
        [.. OpenWindows(frame, blurred, keys).Where(o => o.Name != "M haritası")];

    /// <summary>The windows being closed before the trip this tick (null: done, the M map opened).</summary>
    private List<BotAction>? TripClearTick(Frame frame, TimeSpan now, bool blurred)
    {
        if (_tripClearUntil is not { } until)
            return null;
        if (now < _tripClearNext)
            return [];
        var open = TripWindows(frame, blurred, Profile.Keys);
        // Nothing seen twice in a row (a window closing fades a moment): the M map opened.
        if (open.Count == 0 && ++_tripClearQuiet < 2)
        {
            _tripClearNext = now + TimeSpan.FromMilliseconds(400);
            return [];
        }
        if (open.Count == 0 || now >= until)
        {
            if (open.Count > 0)
                _log($"🪟 Yola çıkmadan önce {string.Join(", ", open.Select(o => o.Name))} kapatılamadı; yine de yola çıkılıyor.");
            _tripClearUntil = null;
            OpenMap(now);
            return [];
        }
        _tripClearQuiet = 0;
        _log($"🪟 Yola çıkmadan önce açık kalan pencere kapatılıyor: {open[0].Name}.");
        _tripClearNext = now + ClearGap;
        return [open[0].Close];
    }

    private void OpenMap(TimeSpan now)
    {
        _trackAnchor = null;
        _mapLook = MapLook.Opening;
        // The camera key held first (the M key pressed after it): the map waited for from then.
        _mapLookSince = now < _cameraWaitUntil ? _cameraWaitUntil : now;
        _mapGoodAt = _mapLookSince;
        _mapOpenTries = 1;
        _mapMissSince = null;
        _bigFix = null;
        Enqueue([new KeyTapAction(Profile.Keys.Map)]);
    }

    private void CloseMap(TimeSpan now)
    {
        _mapLook = MapLook.Closing;
        _mapLookSince = now;
        Enqueue([new KeyTapAction(Profile.Keys.Map)]);
    }

    /// <summary>The M map this tick: opened, read, closed (true: the brain waits meanwhile — opening, closing).</summary>
    private bool MapTick(Frame frame, TimeSpan now, VisionBrain brain)
    {
        switch (_mapLook)
        {
            case MapLook.Opening:
                if (ScreenBigMap.Find(frame) is { } seen)
                {
                    _mapLook = MapLook.Open;
                    _mapReadNext = now;
                    return ReadBigMap(frame, now, seen, brain);
                }
                if (now - _mapLookSince > MapShows)
                {
                    if (_mapOpenTries >= 3)
                    {
                        KeepWindowShot(frame, "m-haritasi-bulunamadi");
                        _tripCant = "M haritası açılmadı ya da tanınmadı";
                        _mapLook = MapLook.None;
                        return false;
                    }
                    // Not seen: the key pressed again (it may not have been taken).
                    _mapOpenTries++;
                    _mapLookSince = now;
                    Enqueue([new KeyTapAction(Profile.Keys.Map)]);
                }
                return true;
            case MapLook.Open:
                if (now < _mapReadNext)
                    return _tripWorld == null;
                _mapReadNext = now + MapReadEvery;
                if (ScreenBigMap.Find(frame) is not { } open)
                {
                    // Not seen for a moment: looked at again a few times before taken as closed.
                    if (_mapMissSince is not { } missed)
                    {
                        _mapMissSince = now;
                        _mapReadNext = now + TimeSpan.FromMilliseconds(250);
                        if (!_mapMissShot)
                        {
                            _mapMissShot = true;
                            KeepWindowShot(frame, "m-haritasi-kayboldu");
                        }
                        return _tripWorld == null;
                    }
                    if (now - missed < MapGone)
                    {
                        _mapReadNext = now + TimeSpan.FromMilliseconds(250);
                        return _tripWorld == null;
                    }
                    // Closed meanwhile (a click, a window of the game): opened again.
                    _log("🗺 M haritası kapanmış görünüyor; yeniden açılıyor.");
                    _mapMissSince = null;
                    _bigMapArea = null;
                    _mapLook = MapLook.Opening;
                    _mapLookSince = now;
                    _mapOpenTries = 1;
                    var release = new List<BotAction>();
                    brain.Pause(release);
                    release.Add(new KeyTapAction(Profile.Keys.Map));
                    Enqueue(release);
                    return true;
                }
                _mapMissSince = null;
                return ReadBigMap(frame, now, open, brain);
            case MapLook.Closing:
                if (ScreenBigMap.Find(frame) is not { } still)
                {
                    _mapLook = MapLook.None;
                    _bigMapArea = null;
                    return false;
                }
                // Still open: its X clicked.
                if (now - _mapLookSince > TimeSpan.FromMilliseconds(1500))
                {
                    _mapLookSince = now;
                    Enqueue([new ClickAction(still.Close)]);
                }
                return true;
        }
        return false;
    }

    /// <summary>The open M map read: the place put right, the way found the first time (true: the brain waits).</summary>
    private bool ReadBigMap(Frame frame, TimeSpan now, ScreenBigMap.Seen seen, VisionBrain brain)
    {
        _bigMapArea = Rectangle.FromLTRB(seen.Picture.Left - 12, seen.Close.Y - 20, seen.Close.X + 16, seen.Picture.Bottom + 12);
        if (Located(frame, seen))
        {
            _mapGoodAt = now;
            if (_tripWorld == null)
                FindWay(brain, frame.Height);
            else
                SendWay(brain, frame.Height, "", false);
        }
        else if (now - _mapGoodAt > MapLostMost)
            _tripCant ??= "M haritasında yer bulunamadı";
        return _tripWorld == null;
    }

    /// <summary>The M map open: the map told by its picture, the arrow's place turned into the map's (true: found).</summary>
    private bool Located(Frame frame, ScreenBigMap.Seen seen)
    {
        if (ScreenBigMap.Arrow(frame, seen.Picture) is not { } arrow)
            return false;
        string? map = _tripMap ?? WhichMap(frame, seen.Picture);
        if (map == null || _terrain.RoadsOf(map) is not { } roads)
        {
            // Not told at the first look (2026-12-11 05:01: the trip for potions given up the very second it began, 9
            // potions left; the same map told on the trip before): given up only when not told for a while.
            var at = _clock.Elapsed;
            _mapUnknownSince ??= at;
            if (at - _mapUnknownSince.Value >= MapUnknownMost)
            {
                KeepWindowShot(frame, "m-haritasi-taninmadi");
                _tripCant = "bu harita tanınmadı (kayıtlı yolları yok)";
            }
            return false;
        }
        _mapUnknownSince = null;
        _tripMap = map;
        double x = roads.StartX + (arrow.X - seen.Picture.Left) / seen.Picture.Width * roads.Columns * RoadMap.Cell;
        double y = roads.StartY + (arrow.Y - seen.Picture.Top) / seen.Picture.Height * roads.Rows * RoadMap.Cell;
        // The little map unread (its corner under the M map, a moment): the place found next time.
        if (!_mapTracker.Known)
            return false;
        // The place on the little map standing still while the M map's arrow walks on (something over the little map):
        // put where the M map says, from the last look both agreed on.
        if (_trackAnchor is { } anchor && anchor.Map == map)
        {
            double walked = Math.Sqrt(Math.Pow(x - anchor.X, 2) + Math.Pow(y - anchor.Y, 2)) / 100;
            if (Frozen((anchor.X, anchor.Y, anchor.MapX, anchor.MapY), x, y, _mapTracker.X, _mapTracker.Y, frame.Height) is { } put)
            {
                _mapTracker.MoveTo(put.X, put.Y);
                _log($"🧭 Küçük haritadaki yer donmuştu (M haritasına göre {walked:0} m yürünmüş); yer M haritasından düzeltildi.");
                _trackAnchor = null;
            }
            else if (walked >= FrozenWalk)
                _trackAnchor = null;
        }
        else if (_trackAnchor is { } other && other.Map != map)
            _trackAnchor = null;
        _bigFix = new BigFix(map, x, y, _mapTracker.X, _mapTracker.Y);
        _trackAnchor ??= _bigFix;
        LearnFarmPlace(_bigFix, frame.Height);
        return true;
    }

    /// <summary>Which kept map the picture is (null: none alike).</summary>
    private string? WhichMap(Frame frame, Rectangle picture)
    {
        var shape = ScreenBigMap.Shape(frame, picture);
        string? best = null;
        double most = ScreenBigMap.SameMap;
        try
        {
            foreach (var file in Directory.GetFiles(_terrain.Folder, "*.yollar.png"))
                if (ScreenBigMap.ShapeOfFile(file) is { } kept && ScreenBigMap.Alikeness(shape, kept) is var like && like > most)
                    (most, best) = (like, Path.GetFileName(file)[..^".yollar.png".Length]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return best;
    }

    /// <summary>A place of the map (world units) on the little map now (its pixels), by the last M map look.</summary>
    private static Point ToLittleMap(BigFix fix, double x, double y, int height)
    {
        double perUnit = MinimapTracker.PixelsPerMetre(height) / 100;
        return new Point(fix.MapX + (int)Math.Round((x - fix.X) * perUnit), fix.MapY + (int)Math.Round((y - fix.Y) * perUnit));
    }

    /// <summary>
    /// The way (world units) across the map, by the kept roads where it can (to the nearest road, along it, off it near
    /// the goal), round the mountains and the spots the bot got caught in; its end the place itself. Null: no roads
    /// kept, or no way found across the map.
    /// </summary>
    private RoadMap.Across? Way(string map, (double X, double Y) from, (double X, double Y) to, VisionBrain brain, BigFix fix, int height)
    {
        if (_terrain.RoadsOf(map) is not { } roads)
            return null;
        // The caught spots are on the little map (its pixels): put on the map by the last M map look.
        double perUnit = MinimapTracker.PixelsPerMetre(height) / 100;
        var caught = brain.BadSpots
            .Select(b => (fix.X + (b.X - fix.MapX) / perUnit, fix.Y + (b.Y - fix.MapY) / perUnit, VisionBrain.BadReach / perUnit))
            .ToList();
        // And the obstacles kept on this map (caught twice, or a tree), by every PARDUS.
        caught.AddRange(VisionObstacles.On(map).Where(s => s.Sure).SelectMany(s => s.Discs(VisionObstacles.Reach)));
        if (PlanWay(map, roads, from, to, EndReach(_sellTrip == SellTrip.Going), caught) is not { } plan)
            return null;
        _tripSource = plan.Source;
        return plan.Way;
    }

    /// <summary>Where the trip's way came from (a taught route, the heat map, the roads), in words.</summary>
    private string _tripSource = "";

    /// <summary>The place first found: the way there (the seller, or back where the trip began) found and started.</summary>
    private void FindWay(VisionBrain brain, int height)
    {
        if (_bigFix is not { } fix)
            return;
        (double X, double Y) here = (fix.X, fix.Y);
        (double X, double Y)? goal;
        string to;
        if (_sellTrip == SellTrip.Going)
        {
            // Back to the farm area's middle when its place is known (learnt at the start), else where the trip began.
            _tripFrom ??= FarmPlaceNow() is { } farm && farm.Map == fix.Map ? (farm.X, farm.Y) : here;
            goal = Seller(fix.Map, here);
            to = "satıcıya";
            if (goal == null)
            {
                _tripCant = $"{fix.Map} haritasında kayıtlı satıcı (Market) yeri yok";
                return;
            }
        }
        else
        {
            goal = _tripFrom;
            to = "farm alanına";
            if (goal == null)
                return;
            if (_homeTrip && _homeMap != fix.Map)
            {
                _tripCant = $"farm alanı başka bir haritada ({_homeMap}; şimdi {fix.Map})";
                return;
            }
        }
        if (Way(fix.Map, here, goal.Value, brain, fix, height) is not { } across)
        {
            // Not walked straight through the trees (what it did before, the log saying "yollardan"): told, given up.
            _tripCant = "haritada oraya giden bir yol bulunamadı (dağlarla çevrili ya da harita kaydı eksik)";
            return;
        }
        _tripWorld = across.Corners;
        _log($"🗺 M haritasından yer bulundu ({fix.Map}: {here.X / 100:0}, {here.Y / 100:0}); {to} {across.Metres:0} m yürünecek {_tripSource}, "
             + $"yolun %{across.RoadShare * 100:0} kadarı yol üstünde ({across.Corners.Count} köşe), harita açık kalacak.");
        SendWay(brain, height, to, true);
    }

    /// <summary>The trip's way handed to the brain (on the little map, by the last M map look).</summary>
    private void SendWay(VisionBrain brain, int height, string to, bool first)
    {
        if (_bigFix is not { } fix || _tripWorld == null)
            return;
        var path = _tripWorld.Select(p => ToLittleMap(fix, p.X, p.Y, height)).ToList();
        if (first)
            brain.StartTrip(path, to, _tripSource.StartsWith("öğretilen", StringComparison.Ordinal));
        else
            brain.UpdateTrip(path);
    }

    /// <summary>The market NPC nearest on the map (kept from before).</summary>
    private static (double X, double Y)? Seller(string map, (double X, double Y) from)
    {
        var places = NpcBook.Shared.On(map, new Vec3(from.X, from.Y, 0));
        var market = places.FirstOrDefault(p => NpcBook.Shops.GetValueOrDefault(p.Vnum) == "Market") ?? places.FirstOrDefault();
        return market == null ? null : (market.X, market.Y);
    }

    /// <summary>The trip's state this tick (not null: the actions this tick, the brain waits).</summary>
    private List<BotAction>? SellTripTick(Frame frame, TimeSpan now, bool blurred, double? hp)
    {
        if (now < _cameraWaitUntil && _visionBrain is { } holding)
        {
            // The camera key held: nothing walked meanwhile.
            var release = new List<BotAction>();
            holding.Pause(release);
            return release;
        }
        if (_sellTrip == SellTrip.None || _visionBrain is not { } brain)
        {
            _tripClearUntil = null;
            return null;
        }
        if (TripClearTick(frame, now, blurred) is { } clearing)
        {
            var hold = new List<BotAction>();
            brain.Pause(hold);
            hold.AddRange(clearing);
            return hold;
        }
        bool wait = MapTick(frame, now, brain);
        if (_tripCant is { } cant)
        {
            _tripCant = null;
            Failed(brain, now, cant);
            return [];
        }
        if (wait)
            return [];
        switch (_sellTrip)
        {
            case SellTrip.Going:
            case SellTrip.Back:
                if (_mapLook == MapLook.Closing)
                    return [];
                if (brain.TripFailed)
                {
                    Failed(brain, now, "yolda takıldı ya da varılamadı");
                    return [];
                }
                if (!brain.TripDone)
                    return null;
                // Arrived: the M map closed first.
                if (_mapLook == MapLook.Open)
                {
                    var release = new List<BotAction>();
                    brain.Pause(release);
                    Enqueue(release);
                    CloseMap(now);
                    return [];
                }
                if (_sellTrip == SellTrip.Back)
                {
                    _sellTrip = SellTrip.None;
                    brain.StopTrip();
                    brain.BackFromTrip();
                    Camera(now, down: false);
                    _log(_homeTrip ? "🧭 Farm alanına yoldan dönüldü; farma devam ediliyor." : "💰 Satış gezisi bitti; farma devam ediliyor.");
                    _homeTrip = false;
                    _homeTripFails = 0;
                    return null;
                }
                // At the seller: the camera over the character again (the seller found on the screen from above).
                if (_cameraLow)
                {
                    Camera(now, down: false);
                    return [];
                }
                _sell ??= new VisionSell(() => Profile, _log, VisionMarket, (page, row, column) => _tripSells && _bagMap.IsBot(page, row, column), _bagMap.Emptied, _pagesLocked, KeepWindowShot,
                    () => VisionPotionNeeds(topUp: true), BagPageSeen, Potions.Left, kind => CouldntBuyVision(kind, _clock.Elapsed), Icons, _bagMap.Release, VisionPotionsUnknown);
                _sell.Start(now);
                _sellHp = hp;
                _sellTrip = SellTrip.Selling;
                return [];
            case SellTrip.Selling:
                // Hit: the selling broken off, its windows still closed by their buttons (ticked on).
                var actions = hp is double hpNow && _sellHp is double was && hpNow < was - 0.02
                    ? _sell!.Abort("karakter vuruldu", blurred) : [];
                if (hp is double seen)
                    _sellHp = seen;
                actions.AddRange(_sell!.Tick(frame, now));
                if (!_sell.Active)
                {
                    if (!_sell.ShopOpened && !_sell.Broken && _shopTries < ShopTriesMost)
                    {
                        _shopTries++;
                        _log($"💰 Satıcının dükkânı açılmadı; birazdan yeniden deneniyor ({_shopTries}. deneme).");
                        _sell.Start(now, TimeSpan.FromSeconds(3));
                        return actions;
                    }
                    if (!_sell.ShopOpened && VisionPotionNeeds(topUp: false).Count > 0)
                    {
                        _sellNext = now + PotionTripAgain;
                        _log($"🧪 İksir alınamadan dönülüyor; satıcıya {PotionTripAgain.TotalMinutes:0} dakika sonra yeniden gidilecek.");
                    }
                    if (_sell.Sold > 0)
                    {
                        if (Profile.NotifySells)
                            Notify($"💰 Satış bitti: {_sell.Sold} eşya satıldı, +{_sell.Yang:N0} yang (vergi düşüldü).\nİksirler tamamlanıp farm alanına dönülüyor.");
                        _sellNext = now + TimeSpan.FromMinutes(2);
                        _bagFullSeenAt = null;
                        _visionBrain?.RoomMade();
                        if (_bagMap.Free >= 0)
                            _freeNow = _bagMap.Free;
                    }
                    _sellTrip = SellTrip.Ready;
                    _readyTries = 0;
                    // A potion key's slot empty (its stack ran out before the trip): filled here, before the way back
                    // (2026-12-12 11:09: filled only back in the farm area, with mobs round it; died meanwhile).
                    bool slotBare = PotionSlots(Profile).Any(s => !_onSlot[(int)s.Kind]);
                    if (slotBare)
                        Array.Fill(_refillTried, TimeSpan.FromDays(-1));
                    _readyNext = now + (slotBare ? ReadySlotLook : TimeSpan.FromMilliseconds(600));
                }
                return actions;
            case SellTrip.Ready:
                // Ready to go back? Every window still open closed first, one at a time, looked at again after each.
                if (now < _readyNext)
                    return [];
                var open = OpenWindows(frame, blurred, Profile.Keys);
                if (open.Count == 0 || ++_readyTries > ReadyTriesMost)
                {
                    _log(open.Count == 0 ? "✅ Ekranda açık pencere yok; farm alanına dönülüyor."
                        : $"🪟 {string.Join(", ", open.Select(o => o.Name))} kapatılamadı; yine de farm alanına dönülüyor.");
                    GoBack(now);
                    return [];
                }
                _log($"🪟 Dönmeden önce açık kalan pencere kapatılıyor: {open[0].Name}.");
                _readyNext = now + ClearGap;
                return [open[0].Close];
        }
        return null;
    }

    /// <summary>Back where the trip began: the M map opened again, the way found from where it is.</summary>
    private void GoBack(TimeSpan now)
    {
        _sellTrip = SellTrip.Back;
        _tripWorld = null;
        _visionBrain?.StopTrip();
        if (_tripFrom == null)
        {
            _sellTrip = SellTrip.None;
            return;
        }
        FindAgain(now);
    }

    /// <summary>The way (to where the trip goes now) found again from where the character is: the M map looked at again.</summary>
    private void FindAgain(TimeSpan now)
    {
        _tripWorld = null;
        _visionBrain?.StopTrip();
        Camera(now, down: true);
        if (_mapLook == MapLook.Open)
            _mapGoodAt = now;
        else
            OpenMap(now);
    }

    private void Failed(VisionBrain brain, TimeSpan now, string why)
    {
        // Not getting nearer the seller: the way found again from here first (before: the sale given up at once).
        if (_sellTrip == SellTrip.Going && brain.TripStalled && _goTries < BackRetries)
        {
            _goTries++;
            _log($"💰 Satıcıya yaklaşılamıyor; yol şimdiki yerden yeniden bulunuyor ({_goTries}. deneme).");
            FindAgain(now);
            return;
        }
        if (_sellTrip == SellTrip.Going && _tripFrom != null)
        {
            // Gone for potions: tried again soon here too (before: only when no way was found; failing on the way
            // left 20 minutes with a few potions).
            bool potions = !_homeTrip && _tripForPotions;
            if (potions)
                _sellNext = now + PotionTripRetry;
            _log($"💰 Satıcıya gidilemedi ({why}); farm alanına dönülüyor. " + (potions
                ? $"İksir için {PotionTripRetry.TotalMinutes:0} dakika sonra yeniden denenecek."
                : "Eşyalar çanta dolunca eskisi gibi atılacak, satış 20 dakika sonra yeniden denenecek."));
            GoBack(now);
            return;
        }
        // The way back failed: found again from where the character is now (the first way may have led into trees).
        if (_sellTrip == SellTrip.Back && _tripFrom != null && _backTries < BackRetries)
        {
            _backTries++;
            _log($"🧭 Farm alanına dönülemedi ({why}); yol şimdiki yerden yeniden bulunuyor ({_backTries}. deneme).");
            GoBack(now);
            return;
        }
        if (_sellTrip == SellTrip.Back)
        {
            // Still out of the area: the straight walk back goes on, a trip by the roads tried again in a while.
            _homeTripNext = now + HomeTripEvery;
            if (++_homeTripFails >= HomeFailsTold && !_homeToldStuck && Profile.NotifyStuck)
            {
                _homeToldStuck = true;
                Notify($"🧱 Bot {_homeTripFails} kez farm alanına dönmeye çalıştı ama varamadı ({why}); bir göz atmak iyi olur.");
            }
        }
        // Gone for potions: tried again soon (20 minutes is longer than the potions left last).
        bool forPotions = !_homeTrip && _tripForPotions;
        if (forPotions)
            _sellNext = now + PotionTripRetry;
        _log(_homeTrip
            ? $"🧭 Farm alanına yoldan dönülemedi ({why}); oraya düz yürümeye devam ediliyor, {HomeTripEvery.TotalMinutes:0} dakika sonra yeniden denenecek."
            : $"💰 Satış gezisi bırakıldı ({why}); bot olduğu yerden devam ediyor. " +
              (forPotions ? $"İksir için {PotionTripRetry.TotalMinutes:0} dakika sonra yeniden denenecek." : "Satış 20 dakika sonra yeniden denenecek."));
        _homeTrip = false;
        _sellTrip = SellTrip.None;
        brain.StopTrip();
        if (_mapLook is MapLook.Open or MapLook.Opening)
            CloseMap(now);
        Camera(now, down: false);
    }

    /// <summary>The trip over but the M map still being closed: closed on (the brain farms meanwhile).</summary>
    private void MapAfterTrip(Frame frame, TimeSpan now)
    {
        if (_sellTrip == SellTrip.None && _mapLook == MapLook.Closing && _visionBrain is { } brain)
            MapTick(frame, now, brain);
    }

    /// <summary>The bot stopped: a trip given up.</summary>
    private List<BotAction> StopSellTrip()
    {
        _sellTrip = SellTrip.None;
        _mapLook = MapLook.None;
        _bigMapArea = null;
        _sellNow = false;
        _homeTrip = false;
        _homeTripNext = TimeSpan.Zero;
        _homeTripFails = 0;
        _homeToldStuck = false;
        _cameraLow = false;
        _cameraWaitUntil = TimeSpan.Zero;
        return _sell?.Abort("bot durdu", stopping: true) ?? [];
    }
}
