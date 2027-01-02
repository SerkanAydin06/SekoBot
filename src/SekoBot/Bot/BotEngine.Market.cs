using SekoBot.Vision;
using SekoBot.Config;
using SekoBot.Input;
using SekoBot.Capture;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// The market. One list per map (<see cref="MarketBook"/>, pazar/pazar-[map].json) is kept up to date
/// all the time, not made anew: on a market map shops that are gone are taken out within half a
/// minute, and every shop window that opens (by the bot or by the player) is written into it.
/// "Pazarı tara" opens the shops not read lately one after another (the nearest first: walk, click
/// the stall like a person, read the items from memory, Esc, on). "Dükkana götür" walks to the shop
/// of an item picked from the list, clicks its stall and leaves its window open. Stalls are opened
/// with a finger tap (<see cref="TouchTap"/>: the game may stay behind, the mouse stays the user's);
/// a real click only when Windows refuses touches. Nothing is ever bought. Memory is only read.
/// </summary>
internal sealed partial class BotEngine
{
    private Task? _marketTask;
    private CancellationTokenSource? _marketCts;
    private volatile string _marketStatus = "";
    private readonly object _marketGate = new();
    private MarketBook? _market;
    private MarketHistory? _history;
    private Dictionary<string, ItemStats> _marketStats = new(StringComparer.CurrentCultureIgnoreCase);
    private DateTime _marketStatsAt = DateTime.MinValue;
    /// <summary>What was told already (shop, item, price, bonuses): a continuous watch reads the same
    /// shops again and again, a find is told once.</summary>
    private readonly HashSet<string> _marketTold = [];
    private readonly List<string> _marketFinds = [];

    /// <summary>The market scan's numbers now (for the main window and the side panel).</summary>
    public (int Round, int Read, int Deals, int Wanted) MarketCounts { get; private set; }

    private readonly MarketPace _marketPace = new();

    /// <summary>The market work for the bot's card in "Tüm günlükler" and Telegram; null: no market work.</summary>
    internal ShopNote? MarketNote => !ScanningMarket ? null
        : new(MarketCounts.Round, MarketCounts.Read, Math.Round(_marketPace.PerMinute(DateTime.Now), 1), MarketCounts.Deals, MarketCounts.Wanted);

    /// <summary>The newest finds (wanted items and deals), newest first, with the time.</summary>
    public List<string> MarketFinds()
    {
        lock (_marketFinds)
            return [.. _marketFinds];
    }

    /// <summary>The newest finds with when and what kind (a deal or a wanted item), newest first.</summary>
    public List<(DateTime At, string Text, bool Deal)> MarketFindsNow()
    {
        lock (_marketFinds)
            return [.. _marketFindItems];
    }
    private readonly List<(DateTime At, string Text, bool Deal)> _marketFindItems = [];

    /// <summary>A shop read in the watch, for the panel: who, their level, how many items, the dearest one, its deals.</summary>
    internal sealed record ShopRead(DateTime At, string Owner, int Level, int Items, string Dearest, long DearestPrice, int Deals);
    private readonly List<ShopRead> _shopsRead = [];

    /// <summary>The shops read last, newest first (40 at most).</summary>
    public List<ShopRead> MarketShopsNow()
    {
        lock (_shopsRead)
            return [.. _shopsRead];
    }

    /// <summary>The round going on, for the status: shops read in it and left, closed ones, new ones waiting, when it
    /// began, when the next one begins (between rounds), the shop read last.</summary>
    internal sealed record MarketRoundNow(int Round, int Read, int Left, int Gone, int NewWaiting, DateTime Started, DateTime? NextAt, string LastShop);
    public MarketRoundNow? MarketRound { get; private set; }
    private string _lastShopRead = "";

    private void Found(string text, bool deal)
    {
        lock (_marketFinds)
        {
            _marketFinds.Insert(0, $"{DateTime.Now:HH:mm}  {text}");
            if (_marketFinds.Count > 40)
                _marketFinds.RemoveAt(_marketFinds.Count - 1);
            _marketFindItems.Insert(0, (DateTime.Now, text, deal));
            if (_marketFindItems.Count > 40)
                _marketFindItems.RemoveAt(_marketFindItems.Count - 1);
        }
        var c = MarketCounts;
        MarketCounts = deal ? c with { Deals = c.Deals + 1 } : c with { Wanted = c.Wanted + 1 };
    }

    /// <summary>A market scan or a walk to a shop is going on.</summary>
    public bool ScanningMarket => _marketTask is { IsCompleted: false };

    /// <summary>How the market scan is going, for the window.</summary>
    public string MarketStatus => _marketStatus;

    /// <summary>Raised from a worker thread when the market scan ended (message for the log).</summary>
    public event Action<string>? MarketScanFinished;

    public static string MarketYang(double price) => MarketBook.Yang(price);

    /// <summary>The newest market report (pazar-….html), when there is one.</summary>
    public static string? LatestReport => Directory.Exists(MarketFolder)
        ? new DirectoryInfo(MarketFolder).GetFiles("pazar-*.html").OrderByDescending(f => f.LastWriteTime).FirstOrDefault()?.FullName
        : null;

    /// <summary>Market lists are kept here.</summary>
    public static string MarketFolder => MarketServers.Folder;
    /// <summary>The folder the list in memory was read from (written back there even when the server changed since).</summary>
    private string? _marketFolder;

    /// <summary>A shop read this recently isn't opened again by a scan (with "skip fresh" on).</summary>
    internal static readonly TimeSpan MarketFreshFor = TimeSpan.FromHours(2);
    /// <summary>A shop this close (world units, 8 m) is clicked; the game walks the rest of the way.</summary>
    internal const double ShopClickFrom = 800;
    /// <summary>The stall is clicked a little above where it stands (on its body, not the ground).</summary>
    internal const double ShopClickHeight = 60;
    /// <summary>A shop whose window didn't open after this many clicks is left out.</summary>
    internal const int ShopTries = 2;
    /// <summary>A stall drawn this close to the character on screen (pixels) is under it: a click there hits the character.</summary>
    internal const double ShopOffCharacterPx = 45;
    /// <summary>This many clicks in a row that opened nothing: clicking doesn't work, the scan stops.</summary>
    internal const int ShopClicksWithoutOpen = 8;

    // ── The list of the map ──

    /// <summary>The market list of a map (loaded once, then kept in memory and saved now and then).</summary>
    private MarketBook MarketOf(string map)
    {
        lock (_marketGate)
        {
            if (_market?.Map != map)
            {
                if (_market is { Changed: true } old)
                    SaveMarket(old);
                _marketFolder = MarketFolder;
                _market = MarketBook.Load(_marketFolder, map);
                _market.Folder = _marketFolder;
                // What the others read since the pool brought the list; from now on it comes at once (a farm or fishing bot too).
                foreach (var r in MarketTogether.Lately(MarketTogether.Key(_marketFolder, map), DateTime.UtcNow))
                    _market.TakeReading(r.Shop, r.Age, DateTime.Now, _market.ListedAt);
                MarketTogether.Came = TakeTogether;
                _history = MarketHistory.Load(_marketFolder, map);
                _market.Sales = MarketSales.Load(_marketFolder, map);
                _marketStatsAt = DateTime.MinValue;
                lock (_worldGate)
                    _market.Skills = _world?.ReadSkillNames() ?? [];
            }
            _market.Wanted = [.. Profile.MarketWanted.Where(w => w.Name.Trim().Length > 0)];
            // What another PARDUS / computer read meanwhile (the shared pool): taken in, those shops aren't opened again.
            if (DateTime.UtcNow - _marketDiskAt > TimeSpan.FromSeconds(20) && _marketFolder != null)
            {
                _marketDiskAt = DateTime.UtcNow;
                _market.TakeFromDisk(_marketFolder);
            }
            return _market;
        }
    }

    private DateTime _marketDiskAt;
    private readonly MarketTime _marketTime = new();

    /// <summary>What another bot read of this same market just now (the user, 2026-12-18: "tüm pazar bilgileri ortak").</summary>
    private void TakeTogether(MarketTogether.Said said)
    {
        if (_market is not { Folder: { } folder } book || MarketTogether.Key(folder, book.Map) != said.Market)
            return;
        if (!ScanningMarket)
        {
            // Farming or fishing: the list shown here stays up to date, nothing is said or saved.
            foreach (var s in said.Shops ?? [])
                if (s?.Shop != null)
                    book.TakeReading(s.Shop, s.Age, DateTime.Now, book.ListedAt);
            return;
        }
        lock (_marketTold)
            foreach (string key in said.Told ?? [])
                _marketTold.Add(key);
        int came = (said.Shops ?? []).Count(s => s?.Shop != null && book.TakeReading(s.Shop, s.Age, DateTime.Now));
        if (came == 0)
            return;
        bool first = _togetherAt == default;
        int all = Interlocked.Add(ref _together, came);
        if (!first && DateTime.UtcNow - _togetherAt < TimeSpan.FromMinutes(30))
            return;
        _togetherAt = DateTime.UtcNow;
        _log(first ? "🤝 Bu pazarı başka bir botla birlikte okuyoruz: onun okuduğu dükkânlar burada yeniden açılmayacak."
            : $"🤝 Son yarım saatte {all} dükkânı öbür bot okudu; onlar burada yeniden açılmadı.");
        Interlocked.Exchange(ref _together, 0);
    }

    private int _together;
    private DateTime _togetherAt;

    /// <summary>The table, the report and the bonus guide (only to look at) are written this often, and when the scan ends.</summary>
    private static readonly TimeSpan MarketTablesEvery = TimeSpan.FromMinutes(10);
    private DateTime _marketTablesAt;

    private string SaveMarket(MarketBook book, bool last = false)
    {
        try
        {
            bool tables = last || DateTime.UtcNow - _marketTablesAt > MarketTablesEvery;
            if (tables)
                _marketTablesAt = DateTime.UtcNow;
            // Its own server's folder: a scan ended by a change of server would write that server's shops into the new one's.
            string folder = book.Folder ?? MarketFolder;
            string report = book.Save(folder, tables ? MapReport.Outlines(_terrain.Of(book.Map)) : "[]", tables, out string json);
            // Today's prices into the price history.
            var history = _history;
            if (history != null && _market == book)
            {
                history.Record(book.Stats(), DateTime.Now);
                history.Save(folder, book.Map);
            }
            book.Sales?.Save(folder, book.Map, DateTime.Now);
            // The bonuses seen go into the bonus book (which bonus on which items, which values), shared by all SekoBots.
            var bonuses = BonusBook.Shared;
            bonuses.LearnFrom(json);
            bonuses.Save();
            if (tables)
                File.WriteAllText(Path.Combine(folder, "efsun-rehberi.html"), bonuses.Html(), new System.Text.UTF8Encoding(false));
            return report;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log("Pazar listesi yazılamadı: " + ex.Message);
            return "";
        }
    }

    /// <summary>
    /// The market list out of memory (saved first if it changed): a farm or fishing bot doesn't need the
    /// tens of thousands of items in it (seen: some 45 MB per SekoBot). Loaded again when wanted.
    /// </summary>
    public void ReleaseMarket(bool evenScanning = false)
    {
        if (ScanningMarket && !evenScanning)
            return;
        lock (_marketGate)
        {
            if (_market is { Changed: true } old)
                SaveMarket(old);
            _market = null;
            _history = null;
            // Another server's prices aren't shown while its own are read.
            _marketStats = new Dictionary<string, ItemStats>();
            _marketStatsAt = DateTime.MinValue;
        }
    }

    // ── For the market window ──

    /// <summary>The market list to show: the map the character is on when it has one, else the market
    /// read last (the window works away from the market too). Null: no market read yet.</summary>
    public MarketBook? CurrentMarket()
    {
        if (World is { MapName.Length: > 0 } world)
        {
            lock (_marketGate)
                if (_market?.Map == world.MapName)
                    return _market;
            if (File.Exists(MarketBook.Stem(MarketFolder, world.MapName) + ".json"))
                return MarketOf(world.MapName);
        }
        lock (_marketGate)
            if (_market != null)
                return _market;
        return LatestMarketMap() is string map ? MarketOf(map) : null;
    }

    /// <summary>The map of the market list written last (pazar-[map].json).</summary>
    internal static string? LatestMarketMap() => LatestMarketMap(MarketFolder);

    /// <summary>What else is kept beside the lists; taken for a list, the market came up empty (2026-12-26: the finds' card was the newest file).</summary>
    private static readonly string[] BesideTheLists = ["pazar-gecmis-", "pazar-satislar-", "pazar-firsatlar-"];

    internal static string? LatestMarketMap(string folder)
    {
        if (!Directory.Exists(folder))
            return null;
        var file = new DirectoryInfo(folder).GetFiles("pazar-*.json")
            .Where(f => !BesideTheLists.Any(b => f.Name.StartsWith(b, StringComparison.Ordinal)) && !System.Text.RegularExpressions.Regex.IsMatch(f.Name, @"^pazar-\d{4}-"))
            .OrderByDescending(f => f.LastWriteTime).FirstOrDefault();
        return file == null ? null : Path.GetFileNameWithoutExtension(file.Name)["pazar-".Length..];
    }

    /// <summary>The price history of the market shown (null: none).</summary>
    public MarketHistory? CurrentHistory()
    {
        CurrentMarket();
        lock (_marketGate)
            return _history;
    }

    /// <summary>Per item name: how many sell it, the cheapest, the average (refreshed every 2 minutes at most).</summary>
    private (IReadOnlyList<int> List, HashSet<string> Names) _junkNames = ([], new(StringComparer.CurrentCultureIgnoreCase));

    /// <summary>An item the user throws away ("At", the user 2026-12-21: Görev Kitabı listed at silly prices): junk in the
    /// market too — no price move, no deal, not among the most sold, no sale advice. By name (the market groups by name).</summary>
    public bool MarketJunk(string key)
    {
        var list = Profile.LootThrow;
        var cached = _junkNames;
        if (!ReferenceEquals(cached.List, list))
            _junkNames = cached = (list, list.Select(ItemBook.NameOf).Where(n => n.Length > 0).ToHashSet(StringComparer.CurrentCultureIgnoreCase));
        return cached.Names.Contains(MarketPrice.NameOf(key));
    }

    /// <summary><see cref="MarketStats"/> without the user's junk.</summary>
    public IReadOnlyDictionary<string, ItemStats> MarketStatsKept() =>
        MarketStats().Where(kv => !MarketJunk(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value, MarketBook.NameComparer);

    public IReadOnlyDictionary<string, ItemStats> MarketStats()
    {
        if (DateTime.Now - _marketStatsAt < TimeSpan.FromMinutes(2))
            return _marketStats;
        if (CurrentMarket() is not { } book)
            return _marketStats;
        _marketStats = book.Stats().DistinctBy(s => s.Name, MarketBook.NameComparer).ToDictionary(s => s.Name, MarketBook.NameComparer);
        _marketStatsAt = DateTime.Now;
        return _marketStats;
    }

    /// <summary>The market list shown, searched (the window: an empty search gives everything).</summary>
    public List<MarketListing> MarketSearch(MarketQuery query, int max) =>
        CurrentMarket()?.Find(query, BonusBook.Shared, max, allowEmpty: true) ?? [];

    /// <summary>Items of the market list of the map the character is on (cheapest first).</summary>
    public List<MarketListing> MarketFind(string query)
    {
        if (World is not { MapName.Length: > 0 } world)
            return [];
        string stem = MarketBook.Stem(MarketFolder, world.MapName);
        lock (_marketGate)
            if (_market?.Map != world.MapName && !File.Exists(stem + ".json"))
                return [];
        return MarketOf(world.MapName).Find(query);
    }

    /// <summary>The market list searched with item group / bonus filters and ordering (see <see cref="MarketQuery"/>).</summary>
    public List<MarketListing> MarketFind(MarketQuery query)
    {
        if (World is not { MapName.Length: > 0 } world)
            return [];
        string stem = MarketBook.Stem(MarketFolder, world.MapName);
        lock (_marketGate)
            if (_market?.Map != world.MapName && !File.Exists(stem + ".json"))
                return [];
        return MarketOf(world.MapName).Find(query, BonusBook.Shared);
    }

    private List<MarketShop> MarketShops()
    {
        lock (_worldGate)
            return _world?.ReadMarketShops() ?? [];
    }

    private ScreenCover? ScreenCoverNow()
    {
        lock (_worldGate)
            return _world?.ReadScreenCover();
    }

    /// <summary>Whether the chat history is open, seen in the picture: its dark blue panel covers the
    /// middle of the screen (the market's ground is green). Memory doesn't tell (seen).</summary>
    private bool ChatHistoryShowing(ScreenCover? cover) =>
        cover?.ChatHistory is Rectangle panel && WithLatestFrame(frame => PanelShowing(frame, panel));

    internal static bool PanelShowing(Frame frame, Rectangle panel)
    {
        var inner = Rectangle.Intersect(Rectangle.Inflate(panel, -panel.Width / 8, -panel.Height / 8), new Rectangle(0, 0, frame.Width, frame.Height));
        if (inner.Width < 20 || inner.Height < 20)
            return false;
        int all = 0, blue = 0;
        for (int y = inner.Top; y < inner.Bottom; y += inner.Height / 12)
            for (int x = inner.Left; x < inner.Right; x += inner.Width / 16)
            {
                var (b, g, r) = frame.Pixel(x, y);
                all++;
                if (b >= g - 10 && b > r + 15 && Math.Max(r, Math.Max(g, b)) < 110)
                    blue++;
            }
        return all > 0 && blue > all / 2;
    }

    /// <summary>The chat history is open over the game (Esc doesn't close it): its X is tapped, and
    /// clicked when a tap didn't close it. True when it was open.</summary>
    private async Task<bool> CloseChatHistoryAsync(InputExecutor input, ScreenCover? cover, CancellationToken token)
    {
        if (cover?.ChatHistoryClose is not Point x || !ChatHistoryShowing(cover))
            return false;
        _log("Sohbet geçmişi penceresi açık (dükkanları kapatıyor); kapatılıyor.");
        bool CloseStillVisible(Point at) => ScreenCoverNow() is { } live && live.ChatHistoryClose.HasValue
            && live.CloseBounds.Contains(at) && ChatHistoryShowing(live);
        await OpenStallAsync(input, BagCleaner.DropClickPoint(x, cover.CloseBounds), yieldMouse: true, token,
            () => ChatHistoryShowing(cover) ? BagCleaner.DropClickPoint(x, cover.CloseBounds) : null, CloseStillVisible);
        await Task.Delay(1000, token);
        if (ChatHistoryShowing(cover))
        {
            var at = BagCleaner.DropClickPoint(x, cover.CloseBounds);
            await input.ClickAndWaitAsync(new ClickAction(at, Slow: true, Fast: true, Yield: true, StillWanted: () => CloseStillVisible(at)), token);
            await Task.Delay(2500, token);
            if (ChatHistoryShowing(cover))
                throw new InvalidOperationException("sohbet geçmişi penceresi kapanmadı; oyunda X ile kapat, sonra yeniden tara.");
        }
        return true;
    }

    /// <summary>Said in the log when the scan ended because no shop opened (looked for after an update, see MainForm.LeftMarket).</summary>
    internal const string NoShopOpened = "denemede hiçbir dükkan açılmadı";
    /// <summary>So many times in a row no shop opened before the continuous watch ends (every 10 minutes from the third on).</summary>
    internal const int ShopMissStreaks = 14;
    /// <summary>After this many clicks that opened nothing the game's trade warning is looked for on the screen.</summary>
    internal const int NoticeAfterMisses = 2;

    /// <summary>
    /// The game's trade warning over the market (2026-12-24 00:26: it swallowed every click, the watch ended): its "Tamam"
    /// clicked, as while throwing items (<see cref="NoticeTick"/>). True: it was there and is gone.
    /// </summary>
    private async Task<bool> CloseNoticeAsync(InputExecutor input, CancellationToken token)
    {
        for (int i = 0; ; i++)
        {
            Point? ok = null;
            try
            {
                if (WithLatestFrame(f => ScreenNotice.Cut(f)) is { } piece)
                    ok = await ScreenNotice.Read(piece);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { } // the reader busy: looked at again
            if (ok is not Point at)
                return i > 0;
            if (i == 4)
            {
                string text = $"⚠ {CharacterName}: oyunun ticaret uyarısı \"Tamam\" ile kapanmıyor; bakman gerekebilir.";
                _log(text);
                Notify(text);
                return false;
            }
            if (i == 0)
                _log("⚠ Oyunun ticaret uyarısı açıldı; \"Tamam\" ile kapatılıyor.");
            await input.ClickAndWaitAsync(new ClickAction(at, Slow: true, Yield: true), token);
            await Task.Delay(1500, token);
        }
    }

    /// <summary>A question about buying left open (it takes every click, no shop opens): answered "Hayır". True: it was there
    /// and is gone.</summary>
    private async Task<bool> CloseBuyQuestionAsync(InputExecutor input, CancellationToken token)
    {
        for (int i = 0; ; i++)
        {
            GameAsk? ask;
            lock (_worldGate)
                ask = _world?.ReadQuestion();
            if (ask is not { No: Point no } || !MarketBook.AsksToBuy(ask.Text))
                return i > 0;
            if (i == 3)
            {
                _log("🛍 Açık kalan satın alma sorusu \"Hayır\" ile kapanmıyor.");
                return false;
            }
            if (i == 0)
                _log("🛍 Satın alma sorusu açık kalmış; \"Hayır\" ile kapatılıyor.");
            await input.ClickAndWaitAsync(new ClickAction(no, Slow: true), token);
            await Task.Delay(1000, token);
        }
    }

    private OpenShop? ShopOpenNow()
    {
        lock (_worldGate)
            return _world?.ReadOpenShop();
    }

    private TimeSpan _marketLookedAt = TimeSpan.FromDays(-1), _marketShopsAt = TimeSpan.FromDays(-1), _marketSavedAt;
    private bool _onMarketMap;
    private string _marketMapSeen = "";
    private (int Id, int Items) _lastOpenShop;

    /// <summary>
    /// On the perception thread, about once a second: on a market map (also when nothing else runs)
    /// a shop window the player opened is written into the list, shops gone from the map are taken
    /// out (every 30 s), and the list is saved when it changed (every minute). The scan and the walk
    /// to a shop do this themselves.
    /// </summary>
    private void WatchMarket(WorldSnapshot? world, TimeSpan now)
    {
        if (world == null || ScanningMarket || now - _marketLookedAt < TimeSpan.FromSeconds(1))
            return;
        _marketLookedAt = now;
        if (world.MapName != _marketMapSeen)
        {
            _marketMapSeen = world.MapName;
            _onMarketMap = false;
            _marketShopsAt = TimeSpan.FromDays(-1);
        }
        if (now - _marketShopsAt >= TimeSpan.FromSeconds(30))
        {
            _marketShopsAt = now;
            var shops = MarketShops();
            _onMarketMap = shops.Count > 0;
            if (_onMarketMap)
            {
                var book = MarketOf(world.MapName);
                int known = book.Shops;
                int gone = book.SetAllShops(shops);
                if (gone > 0)
                    _marketStatus = $"{gone} dükkan kapanmış, listeden çıkarıldı · listede {book.Shops} dükkan, {book.Items} ürün.";
                else if (_marketStatus.Length == 0 && known > 0)
                    _marketStatus = $"Listede {book.Shops} dükkan, {book.Items} ürün (son güncelleme {book.Updated:HH:mm}).";
            }
        }
        if (!_onMarketMap)
            return;
        if (ShopOpenNow() is { Items.Count: > 0 } open && (open.Id, open.Items.Count) != _lastOpenShop)
        {
            _lastOpenShop = (open.Id, open.Items.Count);
            var book = MarketOf(world.MapName);
            bool wasKnown = book.Has(open.Id);
            book.Add(open, DateTime.Now);
            _log($"🛒 Açılan dükkan listeye {(wasKnown ? "işlendi (güncellendi)" : "eklendi")}: {open.Owner}, {open.Items.Count} ürün.");
            Background.Forget(TakePicturesAsync(open, CancellationToken.None), "Eşya resimleri");
        }
        lock (_marketGate)
            if (_market is { Changed: true } changed && now - _marketSavedAt >= TimeSpan.FromMinutes(1))
            {
                _marketSavedAt = now;
                SaveMarket(changed);
            }
    }

    // ── Pazarı tara ──

    private bool CanUseMarket(out string error)
    {
        error = "";
        if (BotRunning)
            error = "Önce botu durdur.";
        else if (ScanningArea || ScanningMarket || Fishing)
            error = Fishing ? "Balık tutuluyor; önce onu durdur." : "Bir tarama ya da yürüyüş zaten sürüyor.";
        else if (GameMinimized)
            error = "Oyun simge durumunda; önce oyunu aç.";
        else if (World == null)
            error = "Oyunun belleği okunamıyor (" + _memoryStatus + ").";
        return error.Length == 0;
    }

    /// <summary>The game on its login screen for this long: thrown out (one odd read isn't).</summary>
    internal static readonly TimeSpan OnLoginFor = TimeSpan.FromSeconds(5);
    private TimeSpan? _marketLoginSince;
    private volatile bool _marketKicked;

    /// <summary>Since when the login screen shows (null: it doesn't), and whether that is long enough to count.</summary>
    internal static (TimeSpan? Since, bool Kicked) LoginSeen(string map, TimeSpan? since, TimeSpan now)
    {
        if (!IsLoginScreen(map))
            return (null, false);
        since ??= now;
        return (since, now - since.Value >= OnLoginFor);
    }

    /// <summary>
    /// The market watched all the time and the game fallen to its login screen (a maintenance, the connection lost): the
    /// watch ended whatever it was doing, and gone back to after the login, as the farm and fishing are (the user,
    /// 2026-12-25; before it only said "harita değişti" and stood there).
    /// </summary>
    private void MarketLoginTick(WorldSnapshot? world, TimeSpan now)
    {
        if (!ScanningMarket || !MarketWatching || _marketKicked)
        {
            _marketLoginSince = null;
            return;
        }
        if (world == null)
            return;
        (_marketLoginSince, bool kicked) = LoginSeen(world.MapName, _marketLoginSince, now);
        if (!kicked)
            return;
        _marketKicked = true;
        _marketCts?.Cancel();
    }

    private void RunMarketTask(InputExecutor input, Func<CancellationToken, Task<string>> work, string failure)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token, input.Lifetime);
        _marketCts = cts;
        _marketKicked = false;
        _marketTask = Task.Run(async () =>
        {
            string message;
            bool fault = false;
            try { using (input) message = await work(cts.Token); }
            catch (OperationCanceledException) { message = "Durduruldu."; }
            catch (Exception ex)
            {
                message = failure + ex.Message;
                fault = true;
            }
            if (input.FatalError is string detail)
            {
                _driverUnavailable = input.UsesInterception;
                message = failure + detail;
            }
            // Also when the watch ended by itself or by an error because of it, moments before the tick saw it.
            if (MarketWatching && input.FatalError == null && (_marketKicked || !cts.IsCancellationRequested && World is { } there && IsLoginScreen(there.MapName)))
            {
                KickedWhileWorking = true;
                fault = false;
                message = "🛒 Oyundan atıldı, giriş ekranında (bakım ya da bağlantı koptu); pazar takibi durdu.";
                Notify(message);
            }
            ActivityEndedItself = MarketWatching && !cts.IsCancellationRequested && !KickedWhileWorking;
            MarketWatchFailed = fault && MarketWatching && input.FatalError == null;
            MarketWatching = false;
            _marketStatus = message;
            _log(message);
            MarketScanFinished?.Invoke(message);
        });
    }

    /// <param name="continuous">The market is watched all the time: when every shop was read the round
    /// starts again (new shops first, the others once their reading is older than the set minutes).</param>
    public bool StartMarketScan(out string error, bool continuous = false)
    {
        if (!CanUseMarket(out error) || !TryOpenActivityInput(out var input, out error))
            return false;
        MarketWatching = continuous;
        ActivityEndedItself = false;
        MarketSince = DateTime.Now;
        RunMarketTask(input, token => ScanMarketAsync(input, continuous, token), ScanFault);
        return true;
    }

    internal const string ScanFault = "Pazar taraması hatası: ";
    /// <summary>The continuous watch ended by an error (not by the user, not by the keyboard/mouse way).</summary>
    public bool MarketWatchFailed { get; private set; }

    /// <summary>The scan going on is the continuous watch.</summary>
    public bool MarketWatching { get; private set; }
    /// <summary>When the market scan / watch going on started.</summary>
    public DateTime? MarketSince { get; private set; }

    public void StopMarketScan() => _marketCts?.Cancel();

    /// <summary>The continuous watch waits this long for the map's shops to appear.</summary>
    internal const int ShopsAppearMs = 60_000;

    private async Task<string> ScanMarketAsync(InputExecutor input, bool continuous, CancellationToken token)
    {
        var shops = MarketShops();
        // Just come into the game: the map is there a while before its shops (2026-12-25 04:04: the watch ended at once).
        for (int waited = 0; continuous && shops.Count == 0 && waited < ShopsAppearMs; waited += 1000)
        {
            _marketStatus = "Dükkânların görünmesi bekleniyor…";
            await Task.Delay(1000, token);
            shops = MarketShops();
        }
        if (shops.Count == 0 || World is not { } start)
            return "Bu haritada pazar dükkanı görünmüyor; önce pazar haritasına gir.";
        var profile = Profile;
        var book = MarketOf(start.MapName);
        int gone = book.SetAllShops(shops);
        var scanStarted = DateTime.Now;
        // The continuous watch reads a shop again once its reading is older than the set minutes.
        var refresh = TimeSpan.FromMinutes(Math.Clamp(profile.MarketRefreshMinutes, 5, 24 * 60));
        var roundStarted = DateTime.Now;
        // With "skip fresh": shops read in the last two hours aren't opened again (new and old ones are).
        // The watch: one read a round at most (a round longer than the refresh time re-read the near shops
        // again and again while the far ones waited: seen 3414 reads for 1868 shops, 202 minutes).
        bool Read(int id) => book.Fresh(id, continuous ? Longer(DateTime.Now - roundStarted, book.Holds(id, refresh))
            : profile.MarketResume ? MarketFreshFor : DateTime.Now - scanStarted, DateTime.Now);
        int toRead = shops.Count(s => !Read(s.Id));
        var tries = new Dictionary<int, int>();
        var random = new Random();
        int readNow = 0;
        int round = 1, roundRead = 0, roundGone = gone, missStreaks = 0;
        MarketCounts = (1, 0, 0, 0);
        _marketPace.Clear();
        _lastShopRead = "";
        MarketRound = new MarketRoundNow(1, 0, toRead, gone, 0, roundStarted, null, "");
        string together = MarketTogether.Key(book.Folder ?? MarketFolder, book.Map);
        _togetherAt = default;
        MarketTogether.Came = TakeTogether;
        bool Left(int id) => MarketTogether.Left(together, id, DateTime.UtcNow);
        // Shops that open while the scan goes on are read first; those standing at the start are read
        // nearest first (going after every never-read one across the market zigzags: seen 5 s a shop).
        var standing = shops.Select(s => s.Id).ToHashSet();
        if (continuous)
            _log($"🔁 Sürekli pazar takibi başladı: yeni açılan dükkanlar hemen, diğerleri {refresh.TotalMinutes:0} dakikada bir, uzun süredir değişmeyenler daha seyrek yeniden okunur. Yalnız \"otomatik al\" yazılan aranan ürünler satın alınır.");
        _log($"🛒 Pazar taraması başladı: {shops.Count} dükkan var, {toRead} tanesi okunacak" +
             (book.Shops > 0 ? $" (listede {book.Shops} dükkan vardı{(gone > 0 ? $", {gone} kapanmış dükkan çıkarıldı" : "")}; " +
                               $"son {(continuous ? $"{refresh.TotalMinutes:0} dakikada" : "2 saatte")} okunanlar atlanıyor)" : "") +
             ". Yalnız \"otomatik al\" yazılan aranan ürünler satın alınır. Durdurmak için " + StopKeys + " ya da DURDUR." +
             (book.Wanted.Count > 0 ? $" Aranan: {string.Join(", ", book.Wanted.Select(w => w.Label() + (w.MaxPrice > 0 ? $" (≤ {MarketBook.Yang(w.MaxPrice)})" : "")))}." : ""));
        bool Done(int id) => Read(id) || tries.GetValueOrDefault(id) >= ShopTries;
        var buyVisited = new Dictionary<int, DateTime>();
        string why = "";
        int missedInARow = 0;
        DateTime? otherMapSince = null;
        ResetShout();
        _marketTime.Reset();
        var quiet = new MarketQuiet();
        var nearest = new Dictionary<int, double>();
        var missedClicks = new Dictionary<int, int>();
        try
        {
            // A window open from before: written down and closed first.
            if (await TakeOpenShop(input, book, token, close: true) is not null)
                readNow++;
            await PrepareForMarket(input, profile, token);
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (World is not { Camera: { } camera } world || State is not { } state)
                {
                    await Task.Delay(500, token);
                    continue;
                }
                if (book.Folder != MarketFolder)
                {
                    why = "sunucu değişti";
                    break;
                }
                // Another map only when it stays so for 5 s (2026-12-18 19:08 one read stopped the watch; it stood still
                // until PARDUS was opened again 24 minutes later).
                if (world.MapName != start.MapName)
                {
                    otherMapSince ??= DateTime.UtcNow;
                    if (DateTime.UtcNow - otherMapSince.Value >= TimeSpan.FromSeconds(5))
                    {
                        why = $"harita değişti: {(world.MapName is { Length: > 0 } m ? m : "okunamadı")}";
                        break;
                    }
                    await Task.Delay(500, token);
                    continue;
                }
                otherMapSince = null;
                if (world.Dead || world.Stats is { } stats && stats.HpFraction < 0.5)
                {
                    why = "karakterin canı azaldı";
                    break;
                }
                if (_marketTime.Tell() is { } spent)
                    _log(spent);
                if (quiet.Told(readNow, DateTime.Now) is { } still)
                    _log(still);
                // A shop that opened late (more than 5 s after the click): read and closed. It used to stay open, and no
                // other stall is clicked while one is (nothing read, nothing written down).
                if (ShopOpenNow() is not null)
                {
                    quiet.Did("geç açılan dükkân kapatıldı");
                    if (await TakeOpenShop(input, book, token, close: true) is { } late)
                    {
                        readNow++;
                        roundRead++;
                        _lastShopRead = late.Owner;
                        MarketCounts = MarketCounts with { Round = round, Read = readNow }; _marketPace.Add(DateTime.Now);
                    }
                    continue;
                }
                shops = MarketShops();
                roundGone += book.SetAllShops(shops); // shops closed meanwhile go out of the list at once
                MarketRound = new MarketRoundNow(round, roundRead, shops.Count(s => !Done(s.Id)), roundGone,
                    shops.Count(s => !standing.Contains(s.Id) && !book.Has(s.Id) && !Done(s.Id)), roundStarted, null, _lastShopRead);
                _marketStatus = continuous
                    ? $"🔁 Takip {round}. tur: bu turda {roundRead} dükkan okundu, {shops.Count(s => !Done(s.Id))} kaldı · listede {book.Shops} dükkan, {book.Items} ürün."
                    : $"Pazar taranıyor: {readNow}/{toRead} dükkan okundu · listede {book.Shops} dükkan, {book.Items} ürün.";
                var cover = ScreenCoverNow();
                if (await CloseChatHistoryAsync(input, cover, token))
                    continue;
                // A game window open (an Esc too many opens the game's menu when the game is slow): closed before a
                // stall is clicked; one that stays open ~30 s stops the scan.
                if (MarketWindowNow() is { Window: not null } or { Readable: false })
                {
                    await MessagesLeftAsync(input, token);
                    string? stuck = await ClearWindowsUntilGone(() => { var w = MarketWindowNow(); return (w.Readable, w.Window); },
                        () => CloseMarketWindowAsync(input, profile.Keys, MarketWindowNow(), token),
                        ms => Task.Delay(ms, token),
                        window => _log($"Oyunda açık pencere var ({WindowName(window)}); dükkana tıklamadan önce kapatılıyor."));
                    if (stuck != null)
                    {
                        why = $"oyunda açık pencere kapanmadı ({WindowName(stuck)}); elle kapatıp yeniden başlat";
                        break;
                    }
                    continue;
                }
                // An answer written on Telegram, then the user's message in the global chat when its time came.
                if (await WhisperInMarketAsync(input, token))
                    continue;
                if (await ShoutIfDueAsync(input, token))
                    continue;
                if (await CameraBackAsync(input, profile, world, camera, token))
                    continue;
                // A wanted item to buy seen earlier at its price: that shop first (bought at once, or told it was sold).
                book.Wanted = [.. Profile.MarketWanted.Where(w => w.Name.Trim().Length > 0)];
                MarketShop? next = null;
                List<MarketBook.Item>? expected = null;
                foreach (var target in book.BuyTargets(shops.Select(s => s.Id).ToHashSet())
                             .OrderBy(t => new Vec3(t.X, t.Y, world.Player.Z).DistanceXY(world.Player)))
                {
                    if (buyVisited.TryGetValue(target.Id, out var visited) && DateTime.Now - visited < BuyRevisit || Left(target.Id))
                        continue;
                    if (tries.GetValueOrDefault(target.Id) >= ShopTries)
                    {
                        buyVisited[target.Id] = DateTime.Now;
                        _log($"🛍 {target.Owner} dükkanı açılamadı; aranan ürün ({string.Join(", ", target.Items.Select(i => i.Name))}) için sonra yeniden denenecek.");
                        continue;
                    }
                    next = shops.FirstOrDefault(s => s.Id == target.Id);
                    expected = target.Items;
                    if (next != null && FirstTime($"buy-go|{target.Id}|{buyVisited.GetValueOrDefault(target.Id).Ticks}"))
                        _log($"🛍 Alınacak ürün daha önce {target.Owner} dükkanında görülmüştü: {string.Join(", ", target.Items.Select(i => $"{i.Name}{(i.Count > 1 ? $" ({i.Count} adet)" : "")} {MarketBook.Yang(i.Price)}"))}; önce oraya gidiliyor.");
                    if (next != null)
                        break;
                }
                // Shops never read (new in the market) come first.
                var unread = shops.Where(s => !standing.Contains(s.Id) && !book.Has(s.Id) && !Done(s.Id)).Select(s => s.Id).ToHashSet();
                bool NotNow(int id) => Done(id) || unread.Count > 0 && !unread.Contains(id);
                // One another bot is going to is left to it, unless nothing else is left.
                next ??= NextShop(shops, world, camera, state, id => NotNow(id) || Left(id)) ?? NextShop(shops, world, camera, state, NotNow);
                if (next == null)
                {
                    if (!continuous)
                        break;
                    // A round done: written down, then the next one once the oldest reading is old enough.
                    SaveMarket(book);
                    var (onMap, neverRead) = book.Coverage();
                    _log($"🔁 {round}. tur bitti ({(DateTime.Now - roundStarted).TotalMinutes:0} dk): {roundRead} dükkan okundu, " +
                         $"{roundGone} kapanan dükkan listeden çıktı. Pazarda {onMap} dükkan, listede {book.Shops} dükkan / {book.Items} ürün" +
                         (neverRead > 0 ? $", {neverRead} dükkan açılamadı" : "") + ".");
                    tries.Clear();
                    nearest.Clear();
                    // A good handful due at once: one walk for them, not one each.
                    var wait = book.DueAt(refresh, DueAtOnce) is DateTime due ? due - DateTime.Now : TimeSpan.Zero;
                    wait = wait < TimeSpan.FromSeconds(20) ? TimeSpan.FromSeconds(20) : wait > TimeSpan.FromMinutes(10) ? TimeSpan.FromMinutes(10) : wait;
                    for (var until = DateTime.Now + wait; DateTime.Now < until && !token.IsCancellationRequested;)
                    {
                        _marketStatus = $"🔁 {round}. tur bitti; yeni tur {(until - DateTime.Now).TotalSeconds:0} sn sonra (yeni açılan dükkan olursa hemen) · listede {book.Shops} dükkan, {book.Items} ürün.";
                        MarketRound = new MarketRoundNow(round, roundRead, 0, roundGone, 0, roundStarted, until, _lastShopRead);
                        await Task.Delay(2000, token);
                        await WhisperInMarketAsync(input, token);
                        await ShoutIfDueAsync(input, token);
                        var now2 = MarketShops();
                        if (now2.Count > 0 && now2.Any(s => !standing.Contains(s.Id) && !book.Has(s.Id)))
                            break; // a new shop opened: read it now (not one that couldn't be opened)
                        // Something to buy (a wanted item added meanwhile): gone to now.
                        book.Wanted = [.. Profile.MarketWanted.Where(w => w.Name.Trim().Length > 0)];
                        if (book.BuyTargets(now2.Select(s => s.Id).ToHashSet()).Any(t => !buyVisited.TryGetValue(t.Id, out var v) || DateTime.Now - v >= BuyRevisit))
                            break;
                    }
                    round++;
                    MarketCounts = MarketCounts with { Round = round };
                    roundRead = roundGone = 0;
                    standing = MarketShops().Select(s => s.Id).ToHashSet() is { Count: > 0 } now3 ? now3 : standing;
                    roundStarted = DateTime.Now;
                    continue;
                }
                MarketTogether.Goes(together, next.Id, DateTime.UtcNow);
                var where = new Vec3(next.X, next.Y, world.Player.Z);
                double away = where.DistanceXY(world.Player);
                // Near and drawn: click its stall (on screen), the game walks up to it and opens it.
                if (ClickPoint(next, world, camera, state, cover) is Point p)
                {
                    // A tap that couldn't be made (the window covered, the mouse in use) uses no try.
                    _marketClickHeld = false;
                    using (_marketTime.In("donma"))
                        await WhileGameStillAsync(token);
                    bool clicked;
                    using (_marketTime.In("tıklama"))
                        clicked = await OpenStallAsync(input, p, yieldMouse: true, token,
                            () => ClickPoint(next, world, camera, state, ScreenCoverNow()), at => StallStillAt(next.Id, at));
                    if (!clicked)
                    {
                        quiet.Did("tezgâha tıklanamadı");
                        // Its picture never holds still (the game walks us about): another shop first. (2026-12-24 14:41: one
                        // such stall kept the watch from reading anything for two and a half minutes.) The mouse in use or
                        // the window minimised isn't the stall's fault.
                        if (!_marketClickHeld && (missedClicks[next.Id] = missedClicks.GetValueOrDefault(next.Id) + 1) % ClicksMissedMost == 0)
                            tries[next.Id] = tries.GetValueOrDefault(next.Id) + 1;
                        await Task.Delay(150, token);
                        continue;
                    }
                    tries[next.Id] = tries.GetValueOrDefault(next.Id) + 1;
                    OpenShop? opened;
                    using (_marketTime.In("açılması"))
                        opened = await WaitForShop(token);
                    if (opened == null)
                        _marketTime.Missed();
                    if (opened != null)
                    {
                        _marketTime.Read();
                        missedInARow = 0;
                        missStreaks = 0;
                        if (await TakeOpenShop(input, book, token, close: true) is { } read)
                        {
                            if (expected != null && read.Id == next.Id)
                            {
                                buyVisited[read.Id] = DateTime.Now;
                                TellSold(read, expected);
                            }
                            readNow++;
                            roundRead++;
                            _lastShopRead = read.Owner;
                            MarketCounts = MarketCounts with { Round = round, Read = readNow }; _marketPace.Add(DateTime.Now);
                        }
                    }
                    else if (++missedInARow >= NoticeAfterMisses && (await CloseBuyQuestionAsync(input, token) || await CloseNoticeAsync(input, token)))
                    {
                        // The clicks under the warning don't count against the shops.
                        quiet.Did("oyunun uyarısı kapatıldı");
                        missedInARow = 0;
                        tries.Clear();
                    }
                    else if (quiet.Did("tıklandı, dükkân açılmadı") && missedInARow >= ShopClicksWithoutOpen)
                    {
                        // The continuous watch waits a little and tries again (something passed over the stalls);
                        // three times in a row: a long wait, tried for two hours (2026-12-24 00:31: it stopped for the night).
                        if (continuous && ++missStreaks < ShopMissStreaks)
                        {
                            bool soon = missStreaks < 3;
                            _log($"{ShopClicksWithoutOpen} denemede hiçbir dükkan açılmadı; {(soon ? "30 sn" : "10 dakika")} sonra yeniden denenecek.");
                            missedInARow = 0;
                            tries.Clear();
                            await Task.Delay(soon ? 30_000 : 600_000, token);
                            continue;
                        }
                        why = $"{ShopClicksWithoutOpen} {NoShopOpened}; karakter dükkanların yanında mı?";
                        break;
                    }
                    if (readNow > 0 && readNow % 25 == 0)
                        SaveMarket(book);
                    await Task.Delay(random.Next(150, 450), token);
                    continue;
                }
                // Further, or near but not to be clicked on screen: walk towards it (it is drawn and
                // clickable once near). Not getting there, or there and still not clickable: one try used.
                if (away <= ShopClickFrom * 0.6)
                {
                    tries[next.Id] = tries.GetValueOrDefault(next.Id) + 1;
                    quiet.Did("yakındaki tezgâh ekranda tıklanacak yerde değildi");
                    using (_marketTime.In("yürüme"))
                        await WalkToAsync(input, where, TimeSpan.FromSeconds(3), token, () => { }, near: 150);
                    continue;
                }
                quiet.Did("uzaktaki dükkâna yüründü");
                using (_marketTime.In("yürüme"))
                    await WalkToAsync(input, where, TimeSpan.FromSeconds(8), token, () => { }, near: ShopClickFrom * 0.6);
                // Not a step nearer than ever before: a try used. (It was counted only from more than 8 m away: a shop 5–8 m
                // off that can't be got to nor clicked was walked to for ever, 202 times in 9 minutes, 2026-12-23 07:30.)
                if (!GotNearer(nearest, next.Id, away, World?.Player is Vec3 now ? now.DistanceXY(where) : away))
                    tries[next.Id] = tries.GetValueOrDefault(next.Id) + 1; // can't get there (a wall, the edge)
            }
        }
        catch (OperationCanceledException)
        {
            why = "durduruldu";
        }
        MarketWatching = false;
        string report = SaveMarket(book, last: true);
        if (continuous)
            return $"🔁 Sürekli pazar takibi bitti ({(why.Length > 0 ? why : "durduruldu")}): {round} tur, {readNow} dükkan okundu. Listede {book.Shops} dükkan, {book.Items} ürün.";
        int failed = shops.Count(s => !Read(s.Id) && tries.GetValueOrDefault(s.Id) >= ShopTries);
        int left = shops.Count(s => !Read(s.Id)) - failed;
        return $"🛒 Pazar taraması {(why.Length > 0 ? $"bitti ({why})" : "bitti")}: {readNow} dükkan okundu" +
               (failed > 0 ? $", {failed} dükkan açılamadı" : "") + (left > 0 ? $", {left} dükkana sıra gelmedi (yeniden basınca sürer)" : "") +
               $". Listede {book.Shops} dükkan, {book.Items} ürün." + (report.Length > 0 ? " Pazar sekmesinde \"📊 Raporu aç\"." : "");
    }

    /// <summary>So many shops due to be read again start a round; so many clicks on one stall that couldn't be made use up a try.</summary>
    internal const int DueAtOnce = 25, ClicksMissedMost = 5;

    private static TimeSpan Longer(TimeSpan a, TimeSpan b) => a > b ? a : b;

    /// <summary>A walk towards a shop counts as getting on when it brought us this much nearer than any before (1.5 m).</summary>
    internal const double ShopNearerBy = 150;

    /// <summary>
    /// Whether a walk to shop <paramref name="id"/> got us nearer than ever before (<paramref name="nearest"/>, kept up
    /// here). Each such walk needs <see cref="ShopNearerBy"/> more, so a shop that can't be got to always runs out of tries.
    /// </summary>
    internal static bool GotNearer(Dictionary<int, double> nearest, int id, double before, double after)
    {
        double best = nearest.TryGetValue(id, out double b) ? b : before;
        bool nearer = after <= best - ShopNearerBy;
        nearest[id] = Math.Min(best, after);
        return nearer;
    }

    /// <summary>What the scan did while no shop was read, told when that lasted (2026-12-23: 5 minutes without a word).</summary>
    internal sealed class MarketQuiet
    {
        internal static readonly TimeSpan After = TimeSpan.FromSeconds(45);
        private readonly Dictionary<string, int> _did = [];
        private int _read = -1;
        private DateTime _since, _toldAt;

        /// <summary>Always true (so it can be written into a condition).</summary>
        public bool Did(string what)
        {
            _did[what] = _did.GetValueOrDefault(what) + 1;
            return true;
        }

        /// <summary>The line to write: no shop read for <see cref="After"/>, then once every two minutes; else null.</summary>
        public string? Told(int read, DateTime now)
        {
            if (read != _read)
            {
                (_read, _since, _toldAt) = (read, now, DateTime.MinValue);
                _did.Clear();
                return null;
            }
            if (now - _since < After || now - _toldAt < TimeSpan.FromMinutes(2))
                return null;
            _toldAt = now;
            string did = _did.Count == 0 ? "bir şey yapılamadı" : string.Join(", ", _did.OrderByDescending(d => d.Value).Select(d => $"{d.Key} ({d.Value} kez)"));
            return $"🔍 {(now - _since).TotalSeconds:0} sn'dir dükkân okunmadı: {did}.";
        }
    }

    /// <summary>The nearest shop to open next; a stall drawn right on the character is passed over (a click there hits the character).</summary>
    private static MarketShop? NextShop(List<MarketShop> shops, WorldSnapshot world, CameraView camera, Vision.GameState state, Func<int, bool> done)
    {
        var meOnScreen = camera.ToScreen(world.Player, state.Width, state.Height);
        bool UnderMe(MarketShop s) => s.Body is Vec3 b && meOnScreen is PointF m &&
            camera.ToScreen(b with { Z = b.Z + ShopClickHeight }, state.Width, state.Height) is PointF q &&
            Math.Sqrt((q.X - m.X) * (q.X - m.X) + (q.Y - m.Y) * (q.Y - m.Y)) < ShopOffCharacterPx;
        var first = MarketBook.Next(shops, world.Player.X, world.Player.Y, done);
        return first != null && UnderMe(first)
            ? MarketBook.Next(shops, world.Player.X, world.Player.Y, id => done(id) || id == first.Id) ?? first
            : first;
    }

    /// <summary>Where to click a shop's stall on screen: near enough, drawn, on the play field, not under
    /// one of the game's windows (the chat line: a tap there opens the chat history); else null.</summary>
    private static Point? ClickPoint(MarketShop shop, WorldSnapshot world, CameraView camera, Vision.GameState state, ScreenCover? cover = null) =>
        new Vec3(shop.X, shop.Y, world.Player.Z).DistanceXY(world.Player) <= ShopClickFrom && shop.Body is Vec3 body &&
        camera.ToScreen(body with { Z = body.Z + ShopClickHeight }, state.Width, state.Height) is PointF p &&
        OnPlayfield(p, state.Width, state.Height) && cover?.Covers(Point.Round(p)) != true
            ? WorldClickPoint(Point.Round(p), state.Width, state.Height, cover)
            : null;

    internal static Point? WorldClickPoint(Point center, int width, int height, ScreenCover? cover = null)
    {
        if (!OnPlayfield(center, width, height) || cover?.Covers(center) == true)
            return null;
        var bounds = new Rectangle(0, 0, width, height);
        for (int attempt = 0; attempt < 12; attempt++)
        {
            var target = BagCleaner.DropClickPoint(center, bounds);
            if (OnPlayfield(target, width, height) && cover?.Covers(target) != true)
                return target;
        }
        return null;
    }

    private bool _touchRefused;
    /// <summary>The last click on a stall was held back by the user's mouse or the minimised window.</summary>
    private bool _marketClickHeld;
    private DateTime _touchToldAt;

    /// <summary>
    /// Another SekoBot is doing a job with the mouse (throwing items away, selling, reviving, writing a
    /// message): the scan waits until it is done, even its short cursor moves would get in the way.
    /// </summary>
    private async Task WaitForOtherMouseJobsAsync(CancellationToken token)
    {
        var busy = MouseUse.Others();
        if (busy.Count == 0)
            return;
        string who = string.Join(", ", busy.Select(n => $"{n}."));
        _log($"⏸ {who} PARDUS fareyle bir iş yapıyor (eşya atma, satış, dirilme ya da mesaj); pazar taraması o bitene kadar bekliyor.");
        var began = DateTime.Now;
        while ((busy = MouseUse.Others()).Count > 0)
        {
            _marketStatus = $"{string.Join(", ", busy.Select(n => $"{n}."))} PARDUS fareyi kullanıyor; pazar taraması bekliyor ({(DateTime.Now - began).TotalSeconds:0} sn).";
            await Task.Delay(500, token);
        }
        _log($"▶ Diğer PARDUS'un işi bitti ({(DateTime.Now - began).TotalSeconds:0} sn beklendi); pazar taraması sürüyor.");
    }

    /// <summary>Opens a stall at a point of the game picture: a finger tap (the game can stay behind
    /// other windows, the cursor stays where the user has it), else a real click.</summary>
    /// <returns>False when nothing was done (the game window is covered or the user is using the
    /// mouse): try again a moment later.</returns>
    private bool StallStillAt(int id, Point at)
    {
        var shop = MarketShops().FirstOrDefault(s => s.Id == id);
        return ShopOpenNow() == null && shop?.Body is Vec3 body && World?.Camera is { } camera && State is { } state
            && camera.ToScreen(body with { Z = body.Z + ShopClickHeight }, state.Width, state.Height) is PointF p
            && Math.Abs(p.X - at.X) <= 6 && Math.Abs(p.Y - at.Y) <= 6 && ScreenCoverNow()?.Covers(at) != true;
    }

    private async Task<bool> OpenStallAsync(InputExecutor input, Point p, bool yieldMouse, CancellationToken token, Func<Point?> retryPoint, Func<Point, bool> wanted)
    {
        await WaitForOtherMouseJobsAsync(token);
        if (!input.UsesInterception && !_touchRefused)
        {
            var player = World?.Player;
            var result = await TouchTap.TapAsync(_window, p, token, wanted: () => wanted(p));
            if (result == TouchResult.Stale) return false;
            if (result == TouchResult.Done)
                return true;
            if (result == TouchResult.Posted)
            {
                // A posted click (the game under other windows) doesn't always take (seen: about a third):
                // when nothing opened in 1.5 s and the character didn't start walking to it, once more, slower.
                for (int waited = 0; waited < 1500; waited += 150)
                {
                    await Task.Delay(150, token);
                    if (ShopOpenNow() != null)
                        return true;
                }
                if (player is Vec3 was && World?.Player is Vec3 now && now.DistanceXY(was) < 30
                    && retryPoint() is Point retry && retry != p)
                    await TouchTap.TapAsync(_window, retry, token, slower: true, wanted: () => wanted(retry));
                return true;
            }
            if (result == TouchResult.Unavailable)
            {
                _touchRefused = true;
                _log("Windows dokunmaya izin vermedi; dükkanlar fareyle açılacak (oyun öne gelir).");
            }
            else
            {
                string text = result == TouchResult.Covered
                    ? "Oyun penceresi simge durumuna küçültülmüş; dükkan açılamıyor. Pencere açılınca devam edilecek (üstünde başka pencere olması sorun değil)."
                    : "Fare kullanılıyor; dükkana dokunmak için farenin durması bekleniyor.";
                _marketStatus = text;
                if (DateTime.Now - _touchToldAt > TimeSpan.FromMinutes(2))
                {
                    _touchToldAt = DateTime.Now;
                    _log(text);
                }
                _marketClickHeld = true;
                await Task.Delay(1000, token);
                return false;
            }
        }
        // A real click (the game in front, the cursor on the stall): clicks posted to the window
        // from the background are ignored on things in the world (seen).
        return await input.ClickAndWaitAsync(new ClickAction(p, Slow: true, Fast: true, Yield: yieldMouse, StillWanted: () => wanted(p)), token);
    }

    /// <summary>The game gets heavier the more shops are opened in it (2026-12-25: 18 shops a minute, 3 two hours later, standing
    /// still for most of each minute; the day before 211 an hour, 821 after it was started anew): from this share of
    /// <see cref="HeavyOver"/> on it is worth starting it anew, not before it ran for <see cref="HeavyAfter"/>.</summary>
    internal const double HeavyShare = 0.35;
    /// <summary>The game holds more memory than the computer has (2026-12-25 05:52: 4.8 GB in a machine of 4, after 43 minutes): Windows
    /// moves it to the disk and back, it only gets worse. 22 % standing still already meant 10 shops a minute instead of 19; opening it anew
    /// takes under two minutes, so earlier.</summary>
    internal const double HeavyShareNoRoom = 0.15;
    internal static readonly TimeSpan HeavyOver = TimeSpan.FromMinutes(10), HeavyAfter = TimeSpan.FromMinutes(45);

    internal static bool Heavy(double share, TimeSpan reading, TimeSpan gameOpen, bool noRoom = false) => share >= (noRoom ? HeavyShareNoRoom : HeavyShare) && reading >= HeavyOver && gameOpen >= HeavyAfter;

    /// <summary>The market watch goes on, but the game stands still so much of the time that it should be started anew: how much; null: it doesn't.</summary>
    /// <param name="noRoom">The game holds more memory than the computer has.</param>
    public double? GameHeavy(TimeSpan gameOpen, bool noRoom) =>
        ScanningMarket && MarketWatching && _freezes.Share(HeavyOver, System.Diagnostics.Stopwatch.GetTimestamp()) is var share && Heavy(share, DateTime.Now - (MarketSince ?? DateTime.Now), gameOpen, noRoom) ? share : null;

    /// <summary>Waits while the game draws nothing (up to <see cref="StillWaitMost"/>, then not again for a while: the picture may
    /// have stopped for another reason).</summary>
    private async Task WhileGameStillAsync(CancellationToken token)
    {
        if (GameStillMsNow < GameStillMs || DateTime.Now < _stillTrustedFrom)
            return;
        for (int waited = 0; GameStillMsNow >= GameStillMs; waited += 100)
        {
            if (waited >= StillWaitMost.TotalMilliseconds)
            {
                _stillTrustedFrom = DateTime.Now + TimeSpan.FromMinutes(5);
                return;
            }
            await Task.Delay(100, token);
        }
    }

    internal static readonly TimeSpan StillWaitMost = TimeSpan.FromSeconds(45);
    private DateTime _stillTrustedFrom;

    /// <summary>Up to 5 s after a click: the character walks over and the server sends the shop.</summary>
    private async Task<OpenShop?> WaitForShop(CancellationToken token)
    {
        for (int waited = 0; waited < 5000; waited += 200)
        {
            await Task.Delay(200, token);
            if (ShopOpenNow() is { } opened)
                return opened;
            // A game standing still can't open it: that time doesn't count.
            await WhileGameStillAsync(token);
        }
        return null;
    }

    private bool FirstTime(string key)
    {
        lock (_marketTold)
        {
            if (_marketTold.Count > 50_000)
                _marketTold.Clear();
            if (!_marketTold.Add(key))
                return false;
        }
        if (!key.StartsWith("buy-", StringComparison.Ordinal) && _market is { Folder: { } folder } book && ScanningMarket)
            MarketTogether.Told(MarketTogether.Key(folder, book.Map), key); // the other bot in this market needn't tell it again
        return true;
    }


    /// <summary>
    /// A good deal: an item without bonuses (stackables, books, stones: their price is comparable) for
    /// sale this much under its usual price (the trimmed average of the market) is told, each sale once.
    /// </summary>
    private int TellDeals(OpenShop shop)
    {
        var profile = Profile;
        if (!profile.MarketDeals || profile.MarketDealPercent <= 0 || OwnCharacters.Has(shop.Owner))
            return 0;
        var stats = MarketStats();
        var history = CurrentHistory();
        var found = new List<string>();
        foreach (var item in shop.Items)
        {
            string name = ItemBook.NameOf(item.Vnum);
            string bonuses = item.Bonuses.Count == 0 ? "" : ItemBonuses.Describe(item.Bonuses);
            string key = MarketPrice.Key(name, bonuses);
            // A skill book / spirit stone whose skill isn't known: all of them share the name, their price says nothing.
            // Against those with the very same bonuses; too few of them: against the nearest poorer ones (worth no less).
            if (!PricedByName(name) || profile.LootThrow.Contains(item.Vnum) || MarketJunk(name) || !stats.TryGetValue(key, out var group) || group.Comparable is not { } s)
                continue;
            bool poorer = !group.Sure;
            // The usual price: today's market price with the last week's days (a day of odd prices doesn't move it).
            double usual = MarketPrice.Usual(s.Average, history?.WeekBefore(key, DateTime.Now) ?? []);
            if (!IsDeal(item.UnitPrice, s with { Average = usual }, profile.MarketDealPercent) || !FirstTime($"deal|{shop.Id}|{item.Vnum}|{item.Price}|{bonuses}"))
                continue;
            found.Add($"{name}{(bonuses.Length > 0 ? $" ({bonuses})" : "")} — tanesi {MarketBook.Yang(item.UnitPrice)} yang ({(poorer ? "daha zayıf efsunluları" : "piyasa")} {MarketBook.Yang(usual)}, " +
                      $"{(s.Sellers > 0 ? s.Sellers : s.Shops)} satıcıya göre, %{(1 - item.UnitPrice / usual) * 100:0} ucuz){(item.Count > 1 ? $", {item.Count} adet" : "")}");
        }
        if (found.Count == 0)
            return 0;
        // One message per shop (a shop full of cheap items is one find, not ten).
        string text = found.Count == 1
            ? $"💎 Kelepir: {found[0]}, satıcı {shop.Owner}."
            : $"💎 {shop.Owner} dükkanında {found.Count} kelepir:\n• " + string.Join("\n• ", found);
        _log(text.Replace("\n", " "));
        Found(text.Replace("\n", " "), deal: true);
        if (profile.MarketNotify)
            Notify(text);
        return found.Count;
    }

    /// <summary>Whether items of this name have one comparable price: not a skill book or spirit stone
    /// whose skill isn't known (they'd all share one name).</summary>
    // A spirit stone has no skill in this game (2026-12-18: stacks of 51–103 at 48–73 thousand a piece): priced by its name.
    internal static bool PricedByName(string name) =>
        !(name.Contains("Kitab", StringComparison.OrdinalIgnoreCase) && !name.Contains(':'));

    /// <summary>Whether a piece price is a deal: at least <paramref name="percent"/> % under the market price of an item
    /// sold by enough different sellers (<see cref="MarketPrice.SureSellers"/>).</summary>
    internal static bool IsDeal(double unitPrice, ItemStats stats, int percent) =>
        stats.Sure && stats.Average > 0 && unitPrice > 0 && unitPrice <= stats.Average * (1 - percent / 100.0);

    /// <summary>The shop window is open: writes it into the list (and tells about wanted items);
    /// with <paramref name="close"/> closes it with Esc and waits until it is gone.</summary>
    private async Task<OpenShop?> TakeOpenShop(InputExecutor input, MarketBook book, CancellationToken token, bool close)
    {
        if (ShopOpenNow() is not { } shop)
            return null;
        // The items come a moment after the window: wait until their number stays the same.
        int last = -1;
        long readSince = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int waited = 0; waited < 2000; waited += 250)
        {
            await Task.Delay(250, token);
            if (ShopOpenNow() is not { } again || again.Id != shop.Id)
                break;
            shop = again;
            if (again.Items.Count == last && last > 0)
                break;
            last = again.Items.Count;
        }
        _marketTime.Add("okuma", System.Diagnostics.Stopwatch.GetElapsedTime(readSince).TotalSeconds);
        bool fresh = !book.Fresh(shop.Id, TimeSpan.FromMinutes(10), DateTime.Now);
        book.Add(shop, DateTime.Now);
        _lastOpenShop = (shop.Id, shop.Items.Count);
        TellOwn(book);
        if (fresh)
        {
            TellFlips(book, shop);
            _log($"🛒 {shop.Owner} ({(OwnCharacters.Has(shop.Owner) ? "kendi dükkânın, " : "")}Sv {shop.Level}): {shop.Items.Count} ürün" +
                 (shop.Items.Count > 0 ? $", en pahalısı {ItemBook.NameOf(shop.Items.MaxBy(i => i.Price)!.Vnum)} {MarketBook.Yang(shop.Items.Max(i => i.Price))} yang" : "") + ".");
            // A wanted item at its price (or cheaper): told at once, also on Telegram (each sale once).
            foreach (var (_, item, price) in book.WantedIn(shop).GroupBy(f => f.Item).Select(g => g.MinBy(f => f.UnitPrice)))
            {
                if (!FirstTime($"{shop.Id}|{item}|{price}"))
                    continue;
                string text = $"🎯 Pazarda bulundu: {item} — tanesi {MarketBook.Yang(price)} yang, satıcı {shop.Owner}.";
                _log(text);
                Found(text, deal: false);
                if (Profile.MarketNotify)
                    Notify(text);
            }
            int deals = TellDeals(shop);
            var dearest = shop.Items.MaxBy(i => i.Price);
            lock (_shopsRead)
            {
                _shopsRead.Insert(0, new ShopRead(DateTime.Now, shop.Owner, shop.Level, shop.Items.Count,
                    dearest != null ? ItemBook.NameOf(dearest.Vnum) : "", dearest?.Price ?? 0, deals));
                if (_shopsRead.Count > 40)
                    _shopsRead.RemoveAt(_shopsRead.Count - 1);
            }
        }
        using (_marketTime.In("resim"))
            await TakePicturesAsync(shop, token);
        await BuyWantedAsync(input, book, shop, token);
        // After the buying: another bot told before it would run here for the same thing.
        if (book.Reading(shop.Id) is { } reading)
            MarketTogether.Read(MarketTogether.Key(book.Folder ?? MarketFolder, book.Map), reading);
        // Closed with Esc, tried again and again (3 presses and one failed memory read ended the whole watch:
        // "Pazar taraması hatası: … dükkanı kapanmadı", 2026-11-30); only a window that stays open ~45 s stops it.
        int pressed = 0, held = 0, still = 0;
        using var closing = _marketTime.In("kapatma");
        bool sent = true;
        if (close && !await CloseShopUntilGone(() => { var w = MarketWindowNow(); return (w.Readable, w.Shop); }, shop.Id,
                async () =>
                {
                    await MessagesLeftAsync(input, token); // over the shop no Esc is pressed
                    var seen = MarketWindowNow();
                    if (seen.Readable && seen.Shop != shop.Id)
                        return;
                    // Gone from the screen while memory still has it (every tenth shop of a slow game, 2026-12-24): the
                    // second Esc opened the game's menu. Memory is waited for a while first.
                    double dark = WithLatestFrame(f => (double?)ScreenStall.Dark(f)) ?? 1;
                    if (pressed > 0 && held < ShopGoneHolds && ScreenStall.Gone(dark))
                    {
                        if (held++ == 0)
                            _log("🔬 Dükkân ekranda kapandı, bellekte hâlâ açık görünüyor; ikinci Esc basılmadan bekleniyor.");
                        return;
                    }
                    // The game stands still (nothing drawn for a while): the Esc is on its way; a second one would open the menu after it.
                    double drawn = GameStillMsNow;
                    if (pressed > 0 && sent && still < ShopStillHolds && drawn >= GameStillMs)
                    {
                        if (still++ == 0)
                            _log($"🔬 Oyun {drawn / 1000:0.0} sn'dir donuk; dükkânı kapatmak için ikinci Esc basılmadan bekleniyor.");
                        // Waited out here, not in rounds: a freeze of 39 s used them up (2026-12-25 02:34, the menu opened).
                        for (int waited = 0; waited < ShopStillMost.TotalMilliseconds && GameStillMsNow >= GameStillMs; waited += 100)
                            await Task.Delay(100, token);
                        return;
                    }
                    if (pressed++ == 1)
                        _log($"🔬 Dükkân ilk Esc ile kapanmadı (açık görünen: {seen.Window ?? "yalnız dükkân"}; ekranda {(ScreenStall.Gone(dark) ? "yok" : "duruyor")}, {held + still} kez beklendi, ilk Esc {(sent ? "basıldı" : "basılamadı")}, son çizim {drawn:0} ms önce).");
                    // What it looked at changed just before the key (a hint window came or went): once more at once, not a round later.
                    for (int again = 0; again < 4 && !(sent = await CloseMarketWindowAsync(input, Profile.Keys, seen, token, shop.Id)); again++)
                    {
                        await Task.Delay(120, token);
                        if ((seen = MarketWindowNow()) is { Readable: true } now && now.Shop != shop.Id)
                            return;
                    }
                },
                ms => Task.Delay(ms, token),
                () => _log($"{shop.Owner} dükkanı hemen kapanmadı; Esc ile yeniden deneniyor.")))
            throw new InvalidOperationException($"{shop.Owner} dükkanı {ShopCloseRounds * PressGapMs / 1000} sn içinde kapanmadı; oyunda elle kapatıp yeniden başlat.");
        return shop;
    }

    /// <summary>A shop gone to for an item to buy isn't gone to again for it sooner than this.</summary>
    internal static readonly TimeSpan BuyRevisit = TimeSpan.FromMinutes(10);

    /// <summary>What sold from the user's own shops, and their shops gone from the market: in the log and on Telegram.</summary>
    private void TellOwn(MarketBook book)
    {
        var (sold, gone) = book.TakeOwnNews(DateTime.Now, TimeSpan.FromMinutes(2));
        foreach (string text in sold.Select(s => OwnShops.Tell(s.Owner, s.Sold, s.Left)).Concat(gone.Select(OwnShops.Tell)))
        {
            _log(text.Replace("\n", " "));
            if (Profile.MarketOwnTell)
                Notify(text);
        }
    }

    /// <summary>An item to buy seen there before is gone from the shop now: sold (or taken back); told, also on Telegram.</summary>
    private void TellSold(OpenShop read, List<MarketBook.Item> expected)
    {
        foreach (var gone in MarketBook.Missing(expected, read))
        {
            string text = $"🛍 Satılmış: {gone.Name}{(gone.Count > 1 ? $" ({gone.Count} adet)" : "")} — {MarketBook.Yang(gone.Price)} yang artık {read.Owner} dükkanında yok.";
            _log(text);
            Found(text, deal: false);
            if (Profile.MarketNotify)
                Notify(text);
        }
    }

    /// <summary>
    /// Wanted items with a count to buy (<see cref="MarketWant.BuyMost"/>) at their price or cheaper are bought from the
    /// open shop: the slot right-clicked (seen in the game: "… Eşyasını 500.000 Yang karşılığında satın almak ister misin?
    /// Evet / Hayır"), "Evet" only when the question is that price, then the yang has to go down by it. Anything odd: "Hayır"
    /// and the shop is left.
    /// </summary>
    private async Task BuyWantedAsync(InputExecutor input, MarketBook book, OpenShop shop, CancellationToken token)
    {
        var buy = book.BuyableIn(shop);
        if (buy.Count == 0)
            return;
        await WaitForOtherMouseJobsAsync(token);
        var bought = new HashSet<int>();
        foreach (var (want, item, name) in buy)
        {
            // The list is from when the shop was read: what's left to buy may have gone down meanwhile.
            if (bought.Contains(item.Slot) || item.Count > want.BuyLeft || item.UnitPrice > want.MaxPrice)
                continue;
            string what = $"{name}{(item.Count > 1 ? $" ({item.Count} adet)" : "")} — {MarketBook.Yang(item.Price)} yang, satıcı {shop.Owner}";
            if (World?.Progress?.Yang is not long yang || yang < item.Price)
            {
                if (FirstTime($"buy-money|{shop.Id}|{item.Slot}|{item.Price}"))
                    _log($"🛍 Alınamadı (yang yetmiyor): {what}.");
                continue;
            }
            Rectangle? slot;
            lock (_worldGate)
                slot = ShopOpenNow()?.Id == shop.Id ? _world?.ShopSlotBounds(item.Slot, item.Vnum) : null;
            if (slot is not { } r)
            {
                _log($"🛍 Alınamadı: dükkân penceresinde yuvası bulunamadı ya da yuvada başka eşya var ({what}).");
                return;
            }
            var at = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
            if (!await input.ClickAndWaitAsync(new ClickAction(at, Slow: true, Right: true, StillWanted: () => ShopOpenNow()?.Id == shop.Id), token))
                return;
            GameAsk? ask = null;
            for (int waited = 0; waited < 3000 && ask == null; waited += 150)
            {
                await Task.Delay(150, token);
                lock (_worldGate)
                    ask = _world?.ReadQuestion();
            }
            if (ask == null)
            {
                _log($"🛍 Alınamadı: sağ tıktan sonra satın alma sorusu gelmedi ({what}).");
                return;
            }
            if (!MarketBook.AsksToBuy(ask.Text, item.Price))
            {
                _log($"🛍 Alınmadı: oyunun sorusu beklenen değil (\"{ask.Text}\"; beklenen {what}); Hayır'a basıldı.");
                if (ask.No is Point no)
                    await input.ClickAndWaitAsync(new ClickAction(no, Slow: true), token);
                return;
            }
            await input.ClickAndWaitAsync(new ClickAction(ask.Yes, Slow: true), token);
            // The yang goes down when the server sold it (someone else may have bought it first).
            // The question still up for the same price: the click didn't reach the game, "Evet" once more, twice at most
            // (2026-12-27 01:19: it stayed open, no shop could be opened after it).
            bool paid = false;
            int again = 0;
            for (int waited = 0; waited < 8000 && !paid; waited += 200)
            {
                await Task.Delay(200, token);
                paid = World?.Progress?.Yang is long now && now <= yang - item.Price;
                if (!paid && waited >= 2400 * (again + 1) && again < 2)
                {
                    again++;
                    GameAsk? still;
                    lock (_worldGate)
                        still = _world?.ReadQuestion();
                    if (still != null && MarketBook.AsksToBuy(still.Text, item.Price))
                    {
                        _log($"🛍 Satın alma sorusu hâlâ açık; Evet'e yeniden basılıyor ({what}).");
                        await input.ClickAndWaitAsync(new ClickAction(still.Yes, Slow: true), token);
                    }
                }
            }
            if (!paid)
            {
                _log($"🛍 Evet'e basıldı ama yang azalmadı; alınmamış olabilir (başkası almış olabilir): {what}.");
                await CloseBuyQuestionAsync(input, token);
                return;
            }
            bought.Add(item.Slot);
            want.Bought += item.Count;
            book.Bought(shop.Id, item, DateTime.Now);
            try { ProfileStore.Save(Profile); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            string text = $"🛍 Satın alındı: {what} (tanesi {MarketBook.Yang(item.UnitPrice)}; {want.Bought}/{want.BuyMost}).";
            _log(text);
            Found(text, deal: false);
            if (Profile.MarketNotify)
                Notify(text);
            await Task.Delay(600, token);
        }
    }

    /// <summary>Rounds of one Esc and <see cref="PressGapMs"/> of looking before a shop window that stays open stops the scan.</summary>
    internal const int ShopCloseRounds = 15;

    /// <summary>Rounds without another Esc while the screen shows no shop but memory still has one.</summary>
    internal const int ShopGoneHolds = 2;
    /// <summary>The game drew nothing for this long: it stands still; so many times it is waited for.</summary>
    internal const int GameStillMs = 1800, ShopStillHolds = 2;
    internal static readonly TimeSpan ShopStillMost = TimeSpan.FromSeconds(75);

    /// <summary>
    /// After a close key, this long before the next one: with the game or the computer slow, a second Esc 1.5 s later
    /// came after the shop had closed and opened the game's menu (the user: "escye fazla basmış oluyor, esc menüsü açılıyor").
    /// </summary>
    internal const int PressGapMs = 3000;

    /// <summary>Rounds of one close key and <see cref="PressGapMs"/> of looking before a game window that stays open stops the scan.</summary>
    internal const int WindowClearRounds = 10;

    /// <summary>
    /// Closes the game's windows open over the market (its Esc menu, the bag, the map, a notice) with their own key, one
    /// press a round, until none is open. The message window isn't pressed on (<see cref="MessagesLeftAsync"/> sees to it); a failed read is looked
    /// at again. Null: none open; else the window still open after <paramref name="rounds"/>.
    /// </summary>
    internal static async Task<string?> ClearWindowsUntilGone(Func<(bool Readable, string? Window)> read, Func<Task> press,
        Func<int, Task> wait, Action<string>? closing = null, int rounds = WindowClearRounds)
    {
        static bool Clear((bool Readable, string? Window) w) => w.Readable && w.Window == null;
        string? last = null;
        for (int round = 0; round < rounds; round++)
        {
            var now = read();
            if (Clear(now))
                return null;
            last = now.Readable ? now.Window : last ?? "pencere durumu okunamadı";
            if (now.Readable && now.Window != GameWorldReader.MessageWindow)
            {
                if (round == 0)
                    closing?.Invoke(now.Window!);
                await press();
            }
            for (int waited = 0; waited < PressGapMs; waited += 150)
            {
                await wait(150);
                if (Clear(read()))
                    return null;
            }
        }
        return last;
    }

    /// <summary>A game window's name in words.</summary>
    internal static string WindowName(string window) => window switch
    {
        "EscMenu" => "Esc menüsü",
        "inventory" => "envanter",
        "equipment" => "ekipman",
        "bigMap" => "büyük harita",
        _ when window == GameWorldReader.MessageWindow => "mesaj penceresi",
        _ => window,
    };

    /// <summary>
    /// Presses the close key until the shop window <paramref name="shopId"/> is gone: once a round (only while it is
    /// read as open), looking every 150 ms. A read that failed is looked at again, not taken as "still open".
    /// <paramref name="slow"/> is told once after the third round. False: still open after <paramref name="rounds"/>.
    /// </summary>
    internal static async Task<bool> CloseShopUntilGone(Func<(bool Readable, int? Shop)> read, int shopId, Func<Task> press,
        Func<int, Task> wait, Action? slow = null, int rounds = ShopCloseRounds)
    {
        static bool Gone((bool Readable, int? Shop) w, int id) => w.Readable && w.Shop != id;
        for (int round = 0; round < rounds; round++)
        {
            var now = read();
            if (Gone(now, shopId))
                return true;
            if (round == 3)
                slow?.Invoke();
            if (now.Readable)
                await press();
            for (int waited = 0; waited < PressGapMs; waited += 150)
            {
                await wait(150);
                if (Gone(read(), shopId))
                    return true;
            }
        }
        return false;
    }

    private (bool Readable, string? Window, int? Shop) MarketWindowNow()
    {
        lock (_worldGate)
        {
            var windows = _world?.ReadWindowsNow();
            if (windows == null) return (false, null, null);
            string? target = windows.Contains(GameWorldReader.MessageWindow) ? GameWorldReader.MessageWindow : PopupWatch.Target(windows);
            int? shop = _world?.ReadOpenShopId();
            return (shop.HasValue, target, shop > 0 ? shop : null);
        }
    }

    /// <returns>False: the key wasn't pressed, what was open changed meanwhile.</returns>
    private async Task<bool> CloseMarketWindowAsync(InputExecutor input, KeyBindings keys,
        (bool Readable, string? Window, int? Shop) expected, CancellationToken token, int? requiredShop = null)
    {
        var action = MarketCloseAction(keys, expected, MarketWindowNow, token, requiredShop);
        if (action == null) return false;
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        input.Enqueue(action with { Completion = done });
        return await done.Task.WaitAsync(token);
    }

    internal static KeyTapAction? MarketCloseAction(KeyBindings keys,
        (bool Readable, string? Window, int? Shop) expected, Func<(bool, string?, int?)> read,
        CancellationToken token, int? requiredShop = null)
    {
        if (!expected.Readable || expected.Window == GameWorldReader.MessageWindow ||
            (expected.Window == null && expected.Shop == null) || (requiredShop.HasValue && expected.Shop != requiredShop))
            return null;
        return new KeyTapAction(PopupWatch.CloseKey(expected.Window, keys))
        {
            StillWanted = () => !token.IsCancellationRequested && read() == expected
        };
    }

    private async Task PrepareForMarket(InputExecutor input, BotProfile profile, CancellationToken token)
    {
        await MessagesLeftAsync(input, token);
        var current = MarketWindowNow();
        for (int i = 0; i < 12 && (!current.Readable || current.Window != null || current.Shop != null); i++)
        {
            token.ThrowIfCancellationRequested();
            await CloseMarketWindowAsync(input, profile.Keys, current, token);
            await Task.Delay(700, token);
            current = MarketWindowNow();
        }
        if (!current.Readable || current.Window != null || current.Shop != null)
            throw new InvalidOperationException("Pazar için ekran hazır değil: " +
                (current.Window ?? (current.Shop.HasValue ? "dükkan açık" : "pencere durumu okunamadı")));
        if (!profile.MarketBirdsEye)
            return;
        _log("Kamera kuş bakışına alınıyor (yukarıdan, uzaktan).");
        input.Enqueue(new KeyHoldAction(profile.Keys.CameraTop, profile.CameraSetupHoldMs));
        input.Enqueue(new KeyHoldAction(profile.Keys.ZoomOut, profile.CameraSetupHoldMs));
        await Task.Delay(2 * profile.CameraSetupHoldMs + 600, token);
    }

    /// <summary>Camera put back from above at most this often; after <see cref="MarketCameraTries"/> tries in a row this long a pause.</summary>
    internal static readonly TimeSpan MarketCameraEvery = TimeSpan.FromSeconds(8), MarketCameraPause = TimeSpan.FromMinutes(2);
    internal const int MarketCameraTries = 3;
    private DateTime _marketCameraAt;
    private int _marketCameraTries;

    /// <summary>The camera seen from above when the scan began, so the shops are found on screen.</summary>
    internal static bool MarketCameraOff(CameraView camera, Vec3 player) =>
        !Brain.BirdView(camera.Pitch, camera.Location.DistanceXY(player) + Math.Abs(camera.Location.Z - player.Z));

    /// <summary>
    /// The camera moved meanwhile during a scan / watch (the user, 2026-12-21: "tarama sürerken kamera kayarsa da
    /// düzeltsin"): put from above and far again, between two shops. Not when the setting is off.
    /// </summary>
    private async Task<bool> CameraBackAsync(InputExecutor input, BotProfile profile, WorldSnapshot world, CameraView camera, CancellationToken token)
    {
        if (!profile.MarketBirdsEye || ShopOpenNow() != null)
            return false;
        if (!MarketCameraOff(camera, world.Player))
        {
            if (_marketCameraTries > 0)
                _log("📷 Kamera yeniden kuş bakışında.");
            _marketCameraTries = 0;
            return false;
        }
        var now = DateTime.Now;
        if (now - _marketCameraAt < (_marketCameraTries >= MarketCameraTries ? MarketCameraPause : MarketCameraEvery))
            return false;
        if (_marketCameraTries >= MarketCameraTries)
            _marketCameraTries = 0;
        _marketCameraTries++;
        _marketCameraAt = now;
        double distance = camera.Location.DistanceXY(world.Player) + Math.Abs(camera.Location.Z - world.Player.Z);
        _log($"📷 Kamera kaymış (açı {camera.Pitch:0}°, uzaklık {distance / 100:0.0} m); yeniden kuş bakışına alınıyor" +
             (_marketCameraTries > 1 ? $" ({_marketCameraTries}. deneme)." : "."));
        input.Enqueue(new KeyHoldAction(profile.Keys.CameraTop, profile.CameraSetupHoldMs));
        input.Enqueue(new KeyHoldAction(profile.Keys.ZoomOut, profile.CameraSetupHoldMs));
        await Task.Delay(2 * profile.CameraSetupHoldMs + 600, token);
        return true;
    }

    // ── Dükkana götür ──

    /// <summary>Walking to a shop gives up after this long.</summary>
    internal static readonly TimeSpan GoToShopFor = TimeSpan.FromMinutes(2);

    /// <summary>"Dükkana götür": walks to the shop selling <paramref name="item"/> and opens it (left open, to buy by hand).</summary>
    public bool StartGoToShop(int shopId, string item, out string error)
    {
        if (!CanUseMarket(out error) || !TryOpenActivityInput(out var input, out error))
            return false;
        RunMarketTask(input, token => GoToShopAsync(input, shopId, item, token), "Dükkana gidilemedi: ");
        return true;
    }

    private async Task<string> GoToShopAsync(InputExecutor input, int shopId, string item, CancellationToken token)
    {
        var start = World!;
        var book = MarketOf(start.MapName);
        var shops = MarketShops();
        if (shops.Count == 0)
            return "Bu haritada pazar dükkanı görünmüyor; listedeki dükkana gitmek için o pazarda ol.";
        book.SetAllShops(shops);
        string owner = book.Find(item).FirstOrDefault(l => l.ShopId == shopId)?.Owner ?? "dükkan";
        if (shops.All(s => s.Id != shopId))
        {
            SaveMarket(book);
            return $"🚶 {owner} dükkanını kapatmış; listeden çıkarıldı. Listede başka satıcıya bak.";
        }
        _log($"🚶 {owner} dükkanına gidiliyor ({item}). Durdurmak için " + StopKeys + " ya da DURDUR.");
        await PrepareForMarket(input, Profile, token);
        var began = DateTime.Now;
        double best = double.MaxValue;
        int stuck = 0, clicks = 0;
        while (DateTime.Now - began < GoToShopFor)
        {
            token.ThrowIfCancellationRequested();
            if (World is not { Camera: { } camera } world || State is not { } state)
            {
                await Task.Delay(500, token);
                continue;
            }
            if (world.MapName != start.MapName)
                return "🚶 Harita değişti; dükkana gidilmedi.";
            var shop = MarketShops().FirstOrDefault(s => s.Id == shopId);
            if (shop == null)
            {
                book.SetAllShops(MarketShops());
                SaveMarket(book);
                return $"🚶 {owner} dükkanını kapatmış; listeden çıkarıldı.";
            }
            _marketStatus = $"{owner} dükkanına gidiliyor: {new Vec3(shop.X, shop.Y, 0).DistanceXY(world.Player) / 100:0} m.";
            var cover = ScreenCoverNow();
            if (await CloseChatHistoryAsync(input, cover, token))
                continue;
            if (ClickPoint(shop, world, camera, state, cover) is Point p && clicks < 4)
            {
                if (!await OpenStallAsync(input, p, yieldMouse: false, token,
                        () => ClickPoint(shop, world, camera, state, ScreenCoverNow()), at => StallStillAt(shop.Id, at)))
                    continue;
                clicks++;
                if (await WaitForShop(token) is { } opened)
                {
                    bool right = opened.Id == shopId;
                    var read = await TakeOpenShop(input, book, token, close: !right);
                    SaveMarket(book);
                    if (right && read != null)
                    {
                        var listing = book.Find(item).Where(l => l.ShopId == shopId).MinBy(l => l.UnitPrice);
                        return listing != null
                            ? $"🛒 {read.Owner} dükkanı açık: {listing.Name} burada, tanesi {MarketBook.Yang(listing.UnitPrice)} yang ({listing.Count} adet). Almak senin elinde."
                            : $"🛒 {read.Owner} dükkanı açık, ama {item} artık satılmıyor (satılmış ya da kaldırılmış); liste güncellendi.";
                    }
                }
                continue;
            }
            // Walk towards it; no nearer for a while: give up.
            var where = new Vec3(shop.X, shop.Y, world.Player.Z);
            await WalkToAsync(input, where, TimeSpan.FromSeconds(6), token, () => { }, near: ShopClickFrom * 0.5);
            double now = World?.Player is Vec3 at ? at.DistanceXY(where) : double.MaxValue;
            if (now < best - 100)
            {
                best = now;
                stuck = 0;
            }
            else if (++stuck >= 4)
                return $"🚶 {owner} dükkanına yol bulunamadı (takıldı). Biraz yaklaştırıp yeniden dene.";
        }
        return clicks >= 4 ? $"🚶 {owner} dükkanı açılamadı (tezgâhına tıklanamadı)." : $"🚶 {owner} dükkanına {GoToShopFor.TotalMinutes:0} dakikada varılamadı.";
    }
}
