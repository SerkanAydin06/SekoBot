using SekoBot.Config;
using SekoBot.Capture;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: selling at the market NPC (never memory). The way there is taught once (the user: "satıcının
/// yanındayım"): the button pressed next to the "Satıcı", then walked to the farm area by the user; the little map's
/// ground kept every few steps on the way. Once the farm area is known again on the little map, the way is turned
/// into the farm area's own map and kept (veri/gorunum-satici.bin). With the bag filling and items the bot picked
/// judged to go: the way walked, the items sold (<see cref="VisionSell"/>), the way walked back.
/// </summary>
internal sealed partial class BotEngine
{
    /// <summary>The way kept: from the farm area to the seller (its points on the farm area's little map), its marks.</summary>
    private VisionAreaFile? _sellerRoute = VisionAreaFile.Load(SellerRoutePath);
    private static string SellerRoutePath => Path.Combine(Config.ProfileStore.Directory, "gorunum-satici.bin");
    public bool VisionSellerKnown => _sellerRoute is { Bad.Count: > 1 };

    /// <summary>Teaching the way: its own map from the seller, the points walked, when the farm area was last looked for.</summary>
    private MinimapTracker? _routeTracker;
    private readonly List<Point> _routePath = [];
    private TimeSpan _routeProbeAt = TimeSpan.FromDays(-1);
    public bool VisionRouteRecording => _routeTracker != null;

    /// <summary>The button: started next to the seller (or stopped when already started).</summary>
    public string ToggleSellerRoute()
    {
        if (_routeTracker != null)
        {
            _routeTracker = null;
            return "🧭 Satıcı yolunu kaydetme iptal edildi.";
        }
        if (BotRunning)
            return "🧭 Satıcı yolunu kaydetmek için önce botu durdur, karakteri satıcının yanına götür.";
        if (VisionAreaFile.Load() is not { Marks.Count: > 0 })
            return "🧭 Önce farm alanı kaydedilmeli (botu farm yerinde bir kez başlat), sonra satıcı yolu kaydedilir.";
        _routeTracker = new MinimapTracker();
        _routePath.Clear();
        return "🧭 Satıcı yolu kaydediliyor: şimdi karakteri kendin farm alanına yürüt. Bot farm alanını küçük haritadan " +
               "tanıyınca yol kendiliğinden kaydedilecek.";
    }

    /// <summary>The kept way forgotten (the items thrown again when the bag fills).</summary>
    public string ForgetSellerRoute()
    {
        _routeTracker = null;
        _sellerRoute = null;
        try { File.Delete(SellerRoutePath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return "🧭 Kayıtlı satıcı yolu silindi; çanta dolunca botun eşyaları eskisi gibi atılacak.";
    }

    /// <summary>Teaching the way: one look at the little map.</summary>
    private void RecordRoute(ScreenMinimap.Disk disk, int height)
    {
        if (_routeTracker is not { } tracker)
            return;
        tracker.Feed(disk);
        if (!tracker.Known)
            return;
        var at = new Point(tracker.X, tracker.Y);
        if (_routePath.Count == 0 || Math.Sqrt(Math.Pow(_routePath[^1].X - at.X, 2) + Math.Pow(_routePath[^1].Y - at.Y, 2)) >= 6)
            _routePath.Add(at);
        var now = _clock.Elapsed;
        if (now - _routeProbeAt < TimeSpan.FromSeconds(1) || _routePath.Count < 3)
            return;
        _routeProbeAt = now;
        if (VisionAreaFile.Load() is not { Marks.Count: > 0 } area)
            return;
        var probe = new MinimapTracker();
        if (!probe.Recognize(disk, area.Marks))
            return;
        // The farm area known: the way turned into its map (the seller first, walked to the farm area).
        int ox = probe.X - tracker.X, oy = probe.Y - tracker.Y;
        double home = Math.Sqrt(Math.Pow(probe.X - area.Home.X, 2) + Math.Pow(probe.Y - area.Home.Y, 2));
        var path = _routePath.Select(p => new Point(p.X + ox, p.Y + oy)).Reverse().ToList();
        var marks = tracker.Marks.Select(m => (m.Disk, m.X + ox, m.Y + oy)).ToList();
        double metres = 0;
        for (int i = 1; i < path.Count; i++)
            metres += Math.Sqrt(Math.Pow(path[i].X - path[i - 1].X, 2) + Math.Pow(path[i].Y - path[i - 1].Y, 2));
        metres /= MinimapTracker.PixelsPerMetre(height);
        var route = new VisionAreaFile(path[^1], marks, path);
        try { route.Save(SellerRoutePath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        _sellerRoute = route;
        _routeTracker = null;
        _log($"🧭 Satıcı yolu kaydedildi ({metres:0} m, {path.Count} nokta; farm alanının merkezine {home / MinimapTracker.PixelsPerMetre(height):0} m). " +
             "Çanta dolarken bot satıcıya bu yoldan gidip botun topladığı tutulmayan eşyaları satacak.");
    }

    /// <summary>A trip to the seller: going, selling, coming back.</summary>
    private enum SellTrip { None, Going, Selling, Back }
    private SellTrip _sellTrip;
    private VisionSell? _sell;
    private TimeSpan _sellNext = TimeSpan.FromDays(-1);
    /// <summary>A trip that failed: not tried again this long (the items thrown meanwhile as before).</summary>
    private static readonly TimeSpan SellAgainAfter = TimeSpan.FromMinutes(20);

    /// <summary>The bag filling with items to go and the way known: off to the seller (true: the trip started).</summary>
    private bool StartSellTripIfDue(TimeSpan now, BotProfile profile, VisionBrain brain, bool few)
    {
        if (_sellTrip != SellTrip.None || now < _sellNext || _sellerRoute is not { Bad.Count: > 1 } route || _bagMap.JunkCount == 0)
            return false;
        if (!few && _bagFullSeenAt == null)
            return false;
        _sellTrip = SellTrip.Going;
        _sellNext = now + SellAgainAfter;
        brain.StartTrip(route.Bad, "satıcıya");
        _log($"💰 Çantada {_freeNow} boş yer kaldı; botun topladığı {_bagMap.JunkCount} yerlik tutulmayan eşya satılmak üzere satıcıya gidiliyor.");
        return true;
    }

    /// <summary>The trip's state this tick (true: the selling uses the game; the brain waits).</summary>
    private List<BotAction>? SellTripTick(Frame frame, TimeSpan now, bool blurred, double? hp)
    {
        if (_sellTrip == SellTrip.None || _visionBrain is not { } brain)
            return null;
        switch (_sellTrip)
        {
            case SellTrip.Going:
                if (brain.TripFailed)
                {
                    _log("💰 Satıcıya gidilemedi (yol bulunamadı ya da takıldı); eşyalar çanta dolunca eskisi gibi atılacak, satış 20 dakika sonra yeniden denenecek.");
                    _sellTrip = SellTrip.Back;
                    brain.StartTrip(Back(), "farm alanına");
                    return null;
                }
                if (!brain.TripDone)
                    return null;
                _sell ??= new VisionSell(() => Profile, _log, VisionMarket, _bagMap.IsJunk, _bagMap.Emptied, _pagesLocked, KeepWindowShot);
                _sell.Start(now);
                _sellHp = hp;
                _sellTrip = SellTrip.Selling;
                var release = new List<BotAction>();
                brain.Pause(release);
                return release;
            case SellTrip.Selling:
                List<BotAction> actions;
                if (hp is double now_hp && _sellHp is double was && now_hp < was - 0.02)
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
                    _sellTrip = SellTrip.Back;
                    brain.StartTrip(Back(), "farm alanına");
                }
                return actions;
            case SellTrip.Back:
                if (brain.TripDone || brain.TripFailed || !brain.Tripping)
                    _sellTrip = SellTrip.None;
                return null;
        }
        return null;
    }

    private double? _sellHp;

    /// <summary>The way back: the kept way the other way round.</summary>
    private List<Point> Back() => _sellerRoute is { Bad: var path } ? [.. Enumerable.Reverse(path)] : [];

    /// <summary>The bot stopped: a trip given up.</summary>
    private List<BotAction> StopSellTrip()
    {
        _sellTrip = SellTrip.None;
        return _sell?.Abort("bot durdu") ?? [];
    }
}
