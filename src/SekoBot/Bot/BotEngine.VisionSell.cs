using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Memory;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: selling at the market NPC (never memory). Where the character is comes from the game's M map: opened
/// a moment, the orange arrow found on its picture (<see cref="ScreenBigMap"/>), the map told by its picture (the
/// ones kept before, haritalar\[map].yollar.png); with the roads and the market NPC's place kept from before (the user:
/// "tüm yolları bellekte yaptığımız zaman bulmuştuk"), the way there is found along the roads. Walked by the little map
/// (its ground's slide), the M map opened again now and then to put the place right. At the seller the items the bot
/// picked and judged to go are sold (<see cref="VisionSell"/>), then the same way back to where the trip began.
/// </summary>
internal sealed partial class BotEngine
{
    /// <summary>A trip to the seller: going, selling, coming back.</summary>
    private enum SellTrip { None, Going, Selling, Back }
    private SellTrip _sellTrip;
    private VisionSell? _sell;
    private TimeSpan _sellNext = TimeSpan.FromDays(-1);
    /// <summary>A trip that failed: not tried again this long (the items thrown meanwhile as before).</summary>
    private static readonly TimeSpan SellAgainAfter = TimeSpan.FromMinutes(20);
    /// <summary>The user asked for a trip now (to try it).</summary>
    private volatile bool _sellNow;
    private double? _sellHp;

    /// <summary>The M map looked at: opening (the key pressed), closing (read, the key pressed again).</summary>
    private enum MapLook { None, Opening, Closing }
    private MapLook _mapLook;
    private TimeSpan _mapLookSince, _mapLookedAt = TimeSpan.FromDays(-1);
    private int _mapLookFails;
    /// <summary>The last look found the place.</summary>
    private bool _lookOk;
    /// <summary>The M map read again this often on the way.</summary>
    private static readonly TimeSpan MapLookEvery = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan MapShows = TimeSpan.FromMilliseconds(2500);

    /// <summary>Where the M map last put the character: the map, its place (world units), the little map's place then.</summary>
    private sealed record BigFix(string Map, double X, double Y, int MapX, int MapY);
    private BigFix? _bigFix;
    /// <summary>The trip's way (world units) and where it began (to come back to).</summary>
    private List<(double X, double Y)>? _tripWorld;
    private (double X, double Y)? _tripFrom;
    private string? _tripMap;

    /// <summary>The button: a trip to the seller now (the bot running), to try it.</summary>
    public string SellTripNow()
    {
        if (!BotRunning || !Profile.ScreenPlay)
            return "💰 Satış denemesi için önce botu görüntü modunda başlat.";
        if (_sellTrip != SellTrip.None)
            return "💰 Zaten bir satış gezisi sürüyor.";
        _sellNow = true;
        _sellNext = TimeSpan.Zero;
        return "💰 Sakin bir anda satıcıya gidilecek (deneme).";
    }

    /// <summary>The bag filling with items to go: off to the seller (true: the trip started).</summary>
    private bool StartSellTripIfDue(TimeSpan now, VisionBrain brain, bool few)
    {
        if (_sellTrip != SellTrip.None || now < _sellNext)
            return false;
        if (!_sellNow && (_bagMap.JunkCount == 0 || (!few && _bagFullSeenAt == null)))
            return false;
        // Nothing kept to find the way with: the items thrown as before.
        if (!Directory.Exists(_terrain.Folder) || Directory.GetFiles(_terrain.Folder, "*.yollar.png").Length == 0)
            return false;
        bool asked = _sellNow;
        _sellNow = false;
        _sellTrip = SellTrip.Going;
        _sellNext = now + SellAgainAfter;
        _tripWorld = null;
        _tripFrom = null;
        _tripMap = null;
        _bigFix = null;
        _mapLookFails = 0;
        brain.StopTrip();
        var release = new List<BotAction>();
        brain.Pause(release);
        Enqueue(release);
        _log(asked ? "💰 Satıcıya gidiliyor (deneme); yer M haritasından bulunuyor."
                   : $"💰 Çantada {_freeNow} boş yer kaldı; botun topladığı {_bagMap.JunkCount} yerlik tutulmayan eşya satılmak üzere satıcıya gidiliyor (yer M haritasından bulunuyor).");
        StartMapLook(now);
        return true;
    }

    private void Enqueue(List<BotAction> actions)
    {
        lock (_botGate)
            if (_input != null)
                foreach (var action in actions)
                    _input.Enqueue(action);
    }

    private void StartMapLook(TimeSpan now)
    {
        _mapLook = MapLook.Opening;
        _mapLookSince = now;
        _lookOk = false;
        Enqueue([new KeyTapAction(Profile.Keys.Map)]);
    }

    /// <summary>The M map being looked at this tick (true: the brain waits meanwhile).</summary>
    private bool MapLookTick(Frame frame, TimeSpan now)
    {
        switch (_mapLook)
        {
            case MapLook.Opening:
                if (ScreenBigMap.Find(frame) is { } seen)
                {
                    Located(frame, seen);
                    _mapLook = MapLook.Closing;
                    _mapLookSince = now;
                    Enqueue([new KeyTapAction(Profile.Keys.Map)]);
                    return true;
                }
                if (now - _mapLookSince > MapShows)
                {
                    _mapLook = MapLook.None;
                    _mapLookedAt = now;
                    _mapLookFails++;
                    KeepWindowShot(frame, "m-haritasi-bulunamadi");
                    _log($"🗺 M haritası açılmadı ya da tanınmadı ({_mapLookFails}. kez).");
                }
                return true;
            case MapLook.Closing:
                if (ScreenBigMap.Find(frame) is not { } open)
                {
                    _mapLook = MapLook.None;
                    _mapLookedAt = now;
                    return false;
                }
                // Still open: its X clicked.
                if (now - _mapLookSince > TimeSpan.FromMilliseconds(1500))
                {
                    _mapLookSince = now;
                    Enqueue([new ClickAction(open.Close)]);
                }
                return true;
        }
        return false;
    }

    /// <summary>The M map open: the map told by its picture, the arrow's place turned into the map's.</summary>
    private void Located(Frame frame, ScreenBigMap.Seen seen)
    {
        if (ScreenBigMap.Arrow(frame, seen.Picture) is not { } arrow)
        {
            _mapLookFails++;
            KeepWindowShot(frame, "m-haritasi-ok-yok");
            _log("🗺 M haritasında karakterin oku bulunamadı.");
            return;
        }
        string? map = _tripMap ?? WhichMap(frame, seen.Picture);
        if (map == null || _terrain.RoadsOf(map) is not { } roads)
        {
            _mapLookFails = 99;
            KeepWindowShot(frame, "m-haritasi-taninmadi");
            _log("🗺 Bu harita tanınmadı (kayıtlı yolları yok); satıcıya gidilemiyor.");
            return;
        }
        _tripMap = map;
        double x = roads.StartX + (arrow.X - seen.Picture.Left) / seen.Picture.Width * roads.Columns * RoadMap.Cell;
        double y = roads.StartY + (arrow.Y - seen.Picture.Top) / seen.Picture.Height * roads.Rows * RoadMap.Cell;
        if (!_mapTracker.Known)
        {
            _mapLookFails++;
            _log("🗺 M haritasında yer bulundu ama küçük harita okunamıyor; biraz sonra yeniden bakılacak.");
            return;
        }
        _bigFix = new BigFix(map, x, y, _mapTracker.X, _mapTracker.Y);
        _mapLookFails = 0;
        _lookOk = true;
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
    private Point ToLittleMap(BigFix fix, double x, double y, int height)
    {
        double perUnit = MinimapTracker.PixelsPerMetre(height) / 100;
        return new Point(fix.MapX + (int)Math.Round((x - fix.X) * perUnit), fix.MapY + (int)Math.Round((y - fix.Y) * perUnit));
    }

    /// <summary>The way (world units) along the kept roads, its end the place itself.</summary>
    private List<(double X, double Y)>? Way(string map, (double X, double Y) from, (double X, double Y) to)
    {
        if (_terrain.RoadsOf(map) is not { } roads)
            return null;
        var along = roads.WayAlong(new Vec3(from.X, from.Y, 0), new Vec3(to.X, to.Y, 0), 8000);
        var way = along?.Select(v => (v.X, v.Y)).ToList() ?? [];
        // Not by road (no road near, or the two not joined): straight there.
        way.Add(to);
        return way;
    }

    /// <summary>The trip's way handed to the brain (on the little map, by the last M map look).</summary>
    private void SendWay(VisionBrain brain, int height, string to, bool first)
    {
        if (_bigFix is not { } fix || _tripWorld == null)
            return;
        var path = _tripWorld.Select(p => ToLittleMap(fix, p.X, p.Y, height)).ToList();
        if (first)
            brain.StartTrip(path, to);
        else
            brain.UpdateTrip(path);
    }

    /// <summary>The trip's state this tick (not null: the actions this tick, the brain waits).</summary>
    private List<BotAction>? SellTripTick(Frame frame, TimeSpan now, bool blurred, double? hp)
    {
        if (_sellTrip == SellTrip.None || _visionBrain is not { } brain)
            return null;
        // The M map being looked at: the brain waits.
        if (_mapLook != MapLook.None)
        {
            if (MapLookTick(frame, now))
                return [];
            AfterLook(brain, frame.Height, now);
            return [];
        }
        switch (_sellTrip)
        {
            case SellTrip.Going:
            case SellTrip.Back:
                if (_mapLookFails >= 3)
                {
                    Failed(brain, now, "yer M haritasından bulunamadı");
                    return [];
                }
                if (!brain.Tripping && !brain.TripDone && !brain.TripFailed && now - _mapLookedAt > TimeSpan.FromSeconds(2))
                {
                    // Not started yet (the last look found nothing): looked again.
                    StartMapLook(now);
                    return [];
                }
                if (brain.TripFailed)
                {
                    Failed(brain, now, "yolda takıldı ya da varılamadı");
                    return null;
                }
                if (brain.TripDone)
                {
                    if (_sellTrip == SellTrip.Back)
                    {
                        _sellTrip = SellTrip.None;
                        _log("💰 Satış gezisi bitti; farma devam ediliyor.");
                        return null;
                    }
                    _sell ??= new VisionSell(() => Profile, _log, VisionMarket, _bagMap.IsJunk, _bagMap.Emptied, _pagesLocked, KeepWindowShot);
                    _sell.Start(now);
                    _sellHp = hp;
                    _sellTrip = SellTrip.Selling;
                    var release = new List<BotAction>();
                    brain.Pause(release);
                    return release;
                }
                // On the way: the place put right by the M map now and then (not while fighting).
                if (brain.TripWalking && now - _mapLookedAt > MapLookEvery)
                {
                    var release = new List<BotAction>();
                    brain.Pause(release);
                    StartMapLook(now);
                    return release;
                }
                return null;
            case SellTrip.Selling:
                List<BotAction> actions;
                if (hp is double hpNow && _sellHp is double was && hpNow < was - 0.02)
                    actions = _sell!.Abort("karakter vuruldu", blurred);
                else
                {
                    if (hp is double seen)
                        _sellHp = seen;
                    actions = _sell!.Tick(frame, now);
                }
                if (!_sell.Active)
                {
                    if (_sell.Sold > 0)
                    {
                        _sellNext = now + TimeSpan.FromMinutes(2);
                        _bagFullSeenAt = null;
                        if (_bagMap.Free >= 0)
                            _freeNow = _bagMap.Free;
                    }
                    GoBack(now);
                }
                return actions;
        }
        return null;
    }

    /// <summary>A look at the M map done: the way found (first) or put right.</summary>
    private void AfterLook(VisionBrain brain, int height, TimeSpan now)
    {
        if (!_lookOk || _bigFix is not { } fix)
            return;
        bool first = _tripWorld == null;
        if (first)
        {
            (double X, double Y) here = (fix.X, fix.Y);
            (double X, double Y)? goal;
            string to;
            if (_sellTrip == SellTrip.Going)
            {
                _tripFrom = here;
                goal = Seller(fix.Map, here);
                to = "satıcıya";
                if (goal == null)
                {
                    _mapLookFails = 99;
                    _log($"💰 {fix.Map} haritasında kayıtlı satıcı (Market) yeri yok; satıcıya gidilemiyor.");
                    return;
                }
            }
            else
            {
                goal = _tripFrom;
                to = "farm alanına";
                if (goal == null)
                {
                    _sellTrip = SellTrip.None;
                    return;
                }
            }
            _tripWorld = Way(fix.Map, here, goal.Value);
            if (_tripWorld == null)
            {
                _mapLookFails = 99;
                return;
            }
            double metres = 0;
            var all = new List<(double X, double Y)> { here };
            all.AddRange(_tripWorld);
            for (int i = 1; i < all.Count; i++)
                metres += Math.Sqrt(Math.Pow(all[i].X - all[i - 1].X, 2) + Math.Pow(all[i].Y - all[i - 1].Y, 2)) / 100;
            _log($"🗺 M haritasından yer bulundu ({fix.Map}: {here.X / 100:0}, {here.Y / 100:0}); {to} yollardan {metres:0} m yürünecek ({_tripWorld.Count} köşe).");
            SendWay(brain, height, to, true);
        }
        else
            SendWay(brain, height, "", false);
    }

    /// <summary>The market NPC nearest on the map (kept from before).</summary>
    private static (double X, double Y)? Seller(string map, (double X, double Y) from)
    {
        var places = NpcBook.Shared.On(map, new Vec3(from.X, from.Y, 0));
        var market = places.FirstOrDefault(p => NpcBook.Shops.GetValueOrDefault(p.Vnum) == "Market") ?? places.FirstOrDefault();
        return market == null ? null : (market.X, market.Y);
    }

    /// <summary>Back the way it came (the place looked at on the M map first).</summary>
    private void GoBack(TimeSpan now)
    {
        _sellTrip = SellTrip.Back;
        _tripWorld = null;
        _mapLookFails = 0;
        _visionBrain?.StopTrip();
        if (_tripFrom == null)
        {
            _sellTrip = SellTrip.None;
            return;
        }
        StartMapLook(now);
    }

    private void Failed(VisionBrain brain, TimeSpan now, string why)
    {
        if (_sellTrip == SellTrip.Going && _tripFrom != null)
        {
            _log($"💰 Satıcıya gidilemedi ({why}); farm alanına dönülüyor. Eşyalar çanta dolunca eskisi gibi atılacak, satış 20 dakika sonra yeniden denenecek.");
            GoBack(now);
            return;
        }
        _log($"💰 Satış gezisi bırakıldı ({why}); bot olduğu yerden devam ediyor. Satış 20 dakika sonra yeniden denenecek.");
        _sellTrip = SellTrip.None;
        brain.StopTrip();
    }

    /// <summary>The bot stopped: a trip given up.</summary>
    private List<BotAction> StopSellTrip()
    {
        _sellTrip = SellTrip.None;
        _mapLook = MapLook.None;
        _sellNow = false;
        return _sell?.Abort("bot durdu") ?? [];
    }
}
