using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: selling at the market NPC by looking, the way a person does (never memory). Next to the "Satıcı":
/// its green name found and read, it is clicked (its shop opens), the inventory opened (I), and on each page only the
/// slots the bot filled itself (everything it picked up) (<see cref="VisionBagMap"/>; the user's own items never) right-clicked:
/// the game asks "… eşyasını N Yang karşılığında satmak ister misin?". The question is read: the item judged again by
/// the name written there: "Evet" (a potion: "Hayır", it is drunk). The slot
/// looked at again (empty: sold). Then the windows closed. Pure logic over the frames: the engine sends the actions.
/// </summary>
internal sealed class VisionSell(Func<BotProfile> profile, Action<string> log, Func<string, double?> market,
    Func<int, int, int, bool> junkSlot, Action<int, int, int, bool> emptied, bool[] pagesLocked, Action<Frame, string>? keep = null,
    Func<List<(PotionKind Kind, int Size, int Have, int Want)>>? potionNeeds = null, Action<int, Frame>? pageSeen = null,
    Func<PotionKind, int?>? potionsLeft = null, Action<PotionKind>? couldntBuy = null, VisionIconBook? icons = null,
    Action<int, int, int, bool>? release = null, Func<bool>? potionsUnknown = null)
{
    private enum Step { FindNpc, ReadNames, AwaitShop, Inventory, Tab, ReadPage, Pick, AwaitQuestion, ReadQuestion, Verify, Buy, BuyWait, Recount, Close, CloseCheck }

    /// <summary>The potion packs still to buy (right-clicked one by one), how many of each kind there were before.</summary>
    private readonly Queue<(PotionKind Kind, Point At, int Count)> _buys = new();
    private readonly Dictionary<PotionKind, int> _before = [];
    /// <summary>The potions looked at for buying (once a visit); the pages counted again after buying.</summary>
    private bool _buyLooked, _recount;
    /// <summary>The potions' number not known at the shop (2026-12-15 09:21: nothing bought, nothing said): the shop
    /// closed, the pages counted (the shop open greys them), then bought as when still short. Once a visit.</summary>
    private bool _countFirst, _countedFirst;
    /// <summary>The buying done again this many times this visit (still short after the count: the rest bought).</summary>
    private int _buyRounds;
    private const int BuyRoundsMost = 2;
    /// <summary>The most packs bought of one kind a visit.</summary>
    private const int MostPacks = 10;
    /// <summary>Between two packs bought. 700 ms lost one pack of 200 most visits (2026-12-09: 5 packs planned, ~270 bought;
    /// two clicks on the same pack that close taken as one).</summary>
    internal static readonly TimeSpan BuyShows = TimeSpan.FromMilliseconds(1400);

    public static readonly TimeSpan Most = TimeSpan.FromMinutes(4);
    private static readonly TimeSpan ShopShows = TimeSpan.FromSeconds(3), WindowShows = TimeSpan.FromMilliseconds(1200),
        TabShows = TimeSpan.FromMilliseconds(600), QuestionMost = TimeSpan.FromSeconds(2), GoneShows = TimeSpan.FromMilliseconds(900),
        SoldMost = TimeSpan.FromSeconds(3), StillAsked = TimeSpan.FromMilliseconds(1500);

    private Step _step;
    private TimeSpan _started, _waitUntil, _stepSince;
    private int _page, _row, _column, _npcTries, _opens, _findTries, _closeTries, _closer;
    /// <summary>The selling couldn't be done (already told why).</summary>
    private bool _failed;
    /// <summary>How long the shop is waited for after the click (longer when the seller stood further off).</summary>
    private TimeSpan _shopWait = ShopShows;
    private readonly Queue<(int Row, int Column)> _cells = new();
    private Task<List<(string Name, Rectangle Label)>>? _names;
    private Task<ScreenQuestion.Reading?>? _question;
    private long _price;
    private string _soldName = "";
    private bool _tall;
    private int _w = 1558, _h = 1000;

    public bool Active { get; private set; }
    public int Sold { get; private set; }
    public long Yang { get; private set; }
    /// <summary>The shop opened this run (false: the NPC wasn't found / didn't open).</summary>
    public bool ShopOpened { get; private set; }
    /// <summary>The selling broken off this run (the character hit).</summary>
    public bool Broken { get; private set; }

    /// <summary>Started (after <paramref name="wait"/>: a try again).</summary>
    public void Start(TimeSpan now, TimeSpan wait = default)
    {
        Active = true;
        ShopOpened = Broken = false;
        Sold = 0;
        Yang = 0;
        _started = now;
        _page = _npcTries = _opens = _findTries = _closeTries = _closer = 0;
        _failed = false;
        _buyLooked = _recount = _countFirst = _countedFirst = false;
        _buyRounds = 0;
        _buys.Clear();
        _before.Clear();
        _cells.Clear();
        _names = null;
        _question = null;
        Go(Step.FindNpc, now, wait);
    }

    /// <summary>
    /// Hit, or the bot stopped. Hit: "Hayır" (Esc) to a question open, then the windows closed by their own buttons
    /// (ticked on). Stopped: one Esc at most. Never Esc blindly: one too many opened the game's Esc menu.
    /// </summary>
    public List<BotAction> Abort(string why, bool blurredNow = false, bool stopping = false)
    {
        if (!Active || !stopping && _step is Step.Close or Step.CloseCheck)
            return [];
        log($"💰 Satış yarıda bırakıldı ({why}).");
        var k = profile().Keys;
        bool asked = blurredNow && _step is Step.AwaitQuestion or Step.ReadQuestion or Step.Verify;
        if (stopping)
        {
            Active = false;
            return blurredNow ? [new KeyTapAction(k.CloseWindow)] : [];
        }
        _failed = true;
        Broken = true;
        _step = Step.Close;
        _waitUntil = TimeSpan.Zero;
        return asked ? [new KeyTapAction(k.CloseWindow)] : [];
    }

    private void Go(Step step, TimeSpan now, TimeSpan wait)
    {
        _step = step;
        _stepSince = now;
        _waitUntil = now + wait;
    }

    public List<BotAction> Tick(Frame frame, TimeSpan now)
    {
        var actions = new List<BotAction>();
        if (!Active || now < _waitUntil)
            return actions;
        var p = profile();
        (_w, _h) = (frame.Width, frame.Height);
        if (now - _started > Most && _step < Step.Close)
        {
            log($"💰 Satış {Most.TotalMinutes:0} dakikayı geçti; pencereler kapatılıyor.");
            Go(Step.Close, now, TimeSpan.Zero);
        }
        switch (_step)
        {
            case Step.FindNpc:
                if (ScreenShop.Open(frame))
                {
                    ShopOpened = true;
                    Go(Step.Inventory, now, TimeSpan.Zero);
                    break;
                }
                if (++_findTries > 6)
                {
                    log("💰 Satıcı ekranda bulunamadı (yeşil \"Satıcı\" yazısı); satış yapılamadı.");
                    keep?.Invoke(frame, "satici-bulunamadi");
                    _failed = true;
                    Go(Step.Close, now, TimeSpan.Zero);
                    break;
                }
                var labels = ScreenNpcs.Labels(frame);
                var pieces = labels.Select(l => (Piece: ScreenNpcs.Cut(frame, l), Label: l)).ToList();
                _names = Task.Run(async () =>
                {
                    var read = new List<(string, Rectangle)>();
                    foreach (var (piece, label) in pieces)
                        read.Add((await Text.Read(piece), label));
                    return read;
                });
                Go(Step.ReadNames, now, TimeSpan.Zero);
                break;
            case Step.ReadNames:
                if (_names is not { IsCompleted: true } names)
                {
                    if (now - _stepSince > TimeSpan.FromSeconds(5))
                        Go(Step.FindNpc, now, TimeSpan.FromSeconds(1));
                    break;
                }
                _names = null;
                var seller = names.IsCompletedSuccessfully ? names.Result.FirstOrDefault(n => ScreenNpcs.Seller(n.Name)) : default;
                if (seller.Name == null)
                {
                    Go(Step.FindNpc, now, TimeSpan.FromSeconds(1));
                    break;
                }
                if (++_npcTries > 3)
                {
                    log("💰 Satıcıya tıklandı ama dükkânı açılmadı; satış yapılamadı.");
                    keep?.Invoke(frame, "dukkan-acilmadi");
                    _failed = true;
                    Go(Step.Close, now, TimeSpan.Zero);
                    break;
                }
                var body = ScreenNpcs.Body(seller.Label, _h);
                if (body.Y > _h * ScreenNpcs.ClickLowest && _closer < 3)
                {
                    // Seen at the bottom of the screen, over the chat: walked nearer first, then looked for again.
                    _closer++;
                    log("💰 Satıcı ekranın en altında (sohbetin üstünde); ona doğru biraz yürünüp yeniden bakılıyor.");
                    actions.Add(new ClickAction(ScreenNpcs.Toward(seller.Label, _w, _h)));
                    _findTries = Math.Max(0, _findTries - 1);
                    Go(Step.FindNpc, now, TimeSpan.FromSeconds(2));
                    break;
                }
                // Not near yet: the click walks the character there first (the shop opens on arriving): waited longer,
                // not clicked again meanwhile.
                double far = Math.Sqrt(Math.Pow(body.X - _w / 2.0, 2) + Math.Pow(body.Y - _h * 0.54, 2)) / _h;
                _shopWait = far > 0.12 ? TimeSpan.FromSeconds(8) : ShopShows;
                actions.Add(new ClickAction(body));
                Go(Step.AwaitShop, now, TimeSpan.FromMilliseconds(700));
                break;
            case Step.AwaitShop:
                if (ScreenShop.Open(frame))
                {
                    ShopOpened = true;
                    log("💰 Satıcının dükkânı açıldı; botun topladığı, tutulmayacak eşyalar satılıyor.");
                    Go(Step.Inventory, now, TimeSpan.FromMilliseconds(300));
                }
                else if (now - _stepSince > _shopWait)
                    Go(Step.FindNpc, now, TimeSpan.Zero);
                break;
            case Step.Inventory:
                if (ScreenInventory.Open(frame))
                {
                    _page = FirstPage(0);
                    Go(Step.Tab, now, TimeSpan.Zero);
                    break;
                }
                if (++_opens > 3)
                {
                    log("💰 Envanter açılmadı (I tuşu); satış yapılamadı.");
                    _failed = true;
                    Go(Step.Close, now, TimeSpan.Zero);
                    break;
                }
                actions.Add(new KeyTapAction(p.Keys.Inventory));
                Go(Step.Inventory, now, WindowShows);
                break;
            case Step.Tab:
                if (_page >= ScreenInventory.Pages)
                {
                    // Sold: the potions running low bought (once), then every page counted again.
                    if (_recount)
                    {
                        _recount = false;
                        _closeTries = 0;
                        // Counted again: still short of the number set (a pack not taken…): the rest bought, the shop
                        // opened again (the user: "sonra kontrol etsin. Eksik olan potu tamamlasın ayardaki sayıya").
                        bool bought = TellBought(), first = _countFirst;
                        _countFirst = false;
                        if ((bought || first) && StillShort() is { } shortOf && _buyRounds < BuyRoundsMost && !_failed)
                        {
                            _buyRounds++;
                            _buyLooked = false;
                            _findTries = _npcTries = _opens = 0;
                            _page = FirstPage(0);
                            log($"🧪 Sayınca {shortOf} hâlâ eksik; satıcıdan bir kez daha alınıyor.");
                            Go(Step.FindNpc, now, TimeSpan.Zero);
                            break;
                        }
                    }
                    else if (!_buyLooked && !_failed && PlanBuys(frame))
                    {
                        Go(Step.Buy, now, TimeSpan.Zero);
                        break;
                    }
                    else if (!_failed && !_countedFirst && potionsUnknown?.Invoke() == true)
                    {
                        _countFirst = _countedFirst = true;
                        log("🧪 İksir sayısı bilinmiyor (dükkân açıkken envanterdeki iksirler gri görünüyor); dükkân kapatılıp sayılıyor, eksikse sonra alınacak.");
                        _recount = true;
                        _closeTries = _opens = 0;
                        if (ScreenShop.Open(frame))
                            actions.Add(new ClickAction(ScreenShop.Close(frame)));
                        Go(Step.Recount, now, GoneShows);
                        break;
                    }
                    actions.Add(new ClickAction(ScreenInventory.Tab(_w, _h, 0)));
                    Go(Step.Close, now, TabShows);
                    break;
                }
                actions.Add(new ClickAction(ScreenInventory.Tab(_w, _h, _page)));
                _pageCheck.Reset();
                Go(Step.ReadPage, now, TabShows);
                break;
            case Step.ReadPage:
                _cells.Clear();
                if (!ScreenInventory.Open(frame) || (!_recount && !ScreenShop.Open(frame)))
                {
                    log("💰 Dükkân ya da envanter kapandı; satış bitiriliyor.");
                    Go(Step.Close, now, TimeSpan.Zero);
                    break;
                }
                // The page surely shown first (its button lit, its slots settled; else clicked again).
                var shown = _pageCheck.Check(frame, _page, actions);
                if (shown == InventoryPageCheck.Result.Wait)
                {
                    _waitUntil = now + InventoryPageCheck.Again;
                    break;
                }
                if (shown == InventoryPageCheck.Result.Failed)
                {
                    log($"💰 Envanterin {_page + 1}. sayfası açılamadı; o sayfa atlandı.");
                    _page = FirstPage(_page + 1);
                    Go(Step.Tab, now, TimeSpan.Zero);
                    break;
                }
                pageSeen?.Invoke(_page, frame);
                if (_recount)
                {
                    _page = FirstPage(_page + 1);
                    Go(Step.Tab, now, TimeSpan.Zero);
                    break;
                }
                for (int r = 0; r < ScreenInventory.Rows; r++)
                    for (int c = 0; c < ScreenInventory.Columns; c++)
                        if (junkSlot(_page, r, c))
                            _cells.Enqueue((r, c));
                Go(Step.Pick, now, TimeSpan.Zero);
                break;
            case Step.Buy:
                if (_buys.Count == 0 || !ScreenShop.Open(frame))
                {
                    if (_buys.Count > 0)
                        log("🧪 Dükkân kapandı; iksir alımı yarıda kaldı.");
                    _buys.Clear();
                    // Every page counted again: what was bought. The shop closed first: with it open the game greys
                    // the bag's potions (their colour gone, none would be counted).
                    _recount = true;
                    _closeTries = _opens = 0;
                    if (ScreenShop.Open(frame))
                        actions.Add(new ClickAction(ScreenShop.Close(frame)));
                    Go(Step.Recount, now, GoneShows);
                    break;
                }
                var buy = _buys.Dequeue();
                actions.Add(new ClickAction(buy.At, Right: true));
                Go(Step.BuyWait, now, BuyShows);
                break;
            case Step.Recount:
                if (ScreenShop.Open(frame) && ++_closeTries <= 3)
                {
                    actions.Add(new ClickAction(ScreenShop.Close(frame)));
                    Go(Step.Recount, now, GoneShows);
                    break;
                }
                if (!ScreenInventory.Open(frame))
                {
                    // The inventory closed with the shop: opened again.
                    if (++_opens > 3)
                    {
                        _recount = false;
                        _before.Clear();
                        Go(Step.Close, now, TimeSpan.Zero);
                        break;
                    }
                    actions.Add(new KeyTapAction(p.Keys.Inventory));
                    Go(Step.Recount, now, WindowShows);
                    break;
                }
                _page = FirstPage(0);
                Go(Step.Tab, now, TimeSpan.Zero);
                break;
            case Step.BuyWait:
                if (ScreenBars.Blurred(frame))
                {
                    // A question instead of the pack bought at once: not answered, no more bought.
                    keep?.Invoke(frame, "iksir-alma-sorusu");
                    log("🧪 İksir alırken oyun bir soru sordu; \"Hayır\" denip alım durduruldu.");
                    actions.Add(new KeyTapAction(p.Keys.CloseWindow));
                    _buys.Clear();
                    Go(Step.Buy, now, GoneShows);
                    break;
                }
                Go(Step.Buy, now, TimeSpan.Zero);
                break;
            case Step.Pick:
                // A window's blur still over the bag (the question just closed): a slot may look other than it is.
                if (ScreenBars.Blurred(frame) && now - _stepSince < SoldMost)
                {
                    _waitUntil = now + TimeSpan.FromMilliseconds(200);
                    break;
                }
                while (_cells.Count > 0)
                {
                    var (r, c) = _cells.Dequeue();
                    if (ScreenInventory.Empty(frame, r, c))
                    {
                        // Gone already (sold late, told not sold): not shown in the side panel any more.
                        emptied(_page, r, c, false);
                        continue;
                    }
                    (_row, _column) = (r, c);
                    _prints = ScreenItemIcon.Prints(frame, r, c);
                    _print = _prints[0];
                    icons?.Glimpse(_print, frame, r, c);
                    actions.Add(new ClickAction(ScreenInventory.Middle(_w, _h, r, c), Right: true));
                    Go(Step.AwaitQuestion, now, TimeSpan.FromMilliseconds(500));
                    return actions;
                }
                _page = FirstPage(_page + 1);
                Go(Step.Tab, now, TimeSpan.Zero);
                break;
            case Step.AwaitQuestion:
                if (ScreenBars.Blurred(frame))
                {
                    var cut = ScreenQuestion.Cut(frame);
                    _question = Task.Run(() => ScreenQuestion.Read(cut));
                    Go(Step.ReadQuestion, now, TimeSpan.Zero);
                }
                else if (now - _stepSince > QuestionMost)
                    Go(Step.Pick, now, TimeSpan.Zero); // no question (an empty part of a tall item…): the next
                break;
            case Step.ReadQuestion:
                if (_question is not { IsCompleted: true } asked)
                {
                    if (now - _stepSince > TimeSpan.FromSeconds(4))
                    {
                        actions.Add(new KeyTapAction(p.Keys.CloseWindow));
                        Go(Step.Pick, now, GoneShows);
                    }
                    break;
                }
                _question = null;
                var read = asked.IsCompletedSuccessfully ? asked.Result : null;
                Answer(read, now, p, actions);
                break;
            case Step.Verify:
                // The blur a moment longer (the question closing): waited a little before taking it for still asked.
                if (ScreenBars.Blurred(frame) && now - _stepSince < StillAsked)
                {
                    _waitUntil = now + TimeSpan.FromMilliseconds(200);
                    break;
                }
                if (ScreenBars.Blurred(frame))
                {
                    // Still asked (the click missed): answered no, the next.
                    actions.Add(new KeyTapAction(p.Keys.CloseWindow));
                    Go(Step.Pick, now, GoneShows);
                    break;
                }
                if (ScreenInventory.Open(frame) && ScreenInventory.Empty(frame, _row, _column))
                {
                    Sold++;
                    Yang += VisionPriceBook.AfterTax(_price); // the seller keeps its cut
                    emptied(_page, _row, _column, _tall);
                    log($"💰 Satıldı: {_soldName} ({_price:N0} yang; vergiden sonra eline {VisionPriceBook.AfterTax(_price):N0} yang).");
                }
                else if (now - _stepSince < SoldMost)
                {
                    // The game empties the slot late at times (seen: "satılamadı" told, the yang come in the chat and
                    // the slot empty a moment later; the side panel kept showing those items): looked at again.
                    _waitUntil = now + TimeSpan.FromMilliseconds(300);
                    break;
                }
                else
                {
                    keep?.Invoke(frame, "satilamadi");
                    log($"💰 {_soldName} satılamadı (yerinde duruyor).");
                }
                Go(Step.Pick, now, TimeSpan.Zero);
                break;
            case Step.Close:
                // The shop first, by its X (the inventory it opened may close with it); a question still open: "Hayır".
                if (ScreenBars.Blurred(frame) && !ScreenShop.Open(frame) && !ScreenInventory.Open(frame))
                    actions.Add(new KeyTapAction(p.Keys.CloseWindow));
                else if (ScreenShop.Open(frame))
                    actions.Add(new ClickAction(ScreenShop.Close(frame)));
                Go(Step.CloseCheck, now, GoneShows);
                break;
            case Step.CloseCheck:
                // Every window closed before going on (left open, the inventory lay over the M map on the way back),
                // each by its own button, looked at again after each (never Esc: one too many opens the Esc menu).
                if (++_closeTries <= 4 && (ScreenShop.Open(frame) || ScreenInventory.Open(frame)))
                {
                    if (ScreenShop.Open(frame))
                        actions.Add(new ClickAction(ScreenShop.Close(frame)));
                    else
                        actions.Add(new KeyTapAction(p.Keys.Inventory));
                    Go(Step.CloseCheck, now, GoneShows);
                    break;
                }
                Active = false;
                if (Sold > 0)
                    log($"💰 Satış bitti: {Sold} eşya satıldı, {Yang:N0} yang kazanıldı (vergiden sonra eline geçen).");
                else if (!_failed)
                    log("💰 Satış bitti: satılacak eşya yoktu.");
                break;
        }
        return actions;
    }

    /// <summary>The packs to buy for the potions running low (the shop and the inventory open): true when there are.</summary>
    private bool PlanBuys(Frame frame)
    {
        _buyLooked = true;
        if (potionNeeds?.Invoke() is not { Count: > 0 } needs || !ScreenShop.Open(frame))
        {
            // Why none bought, in the log (the user 2026-12-15: "potlarını neden tamamlamıyor").
            if (profile().BuyPotions && potionsUnknown?.Invoke() != true && potionsLeft != null)
                log($"🧪 İksir alınmadı: yeterli (can {potionsLeft(PotionKind.Hp)?.ToString() ?? "?"}, mana {potionsLeft(PotionKind.Mp)?.ToString() ?? "?"}; ayar {Math.Max(1, profile().BuyPotionsUpTo)}).");
            return false;
        }
        var packs = ScreenPotions.Shop(frame);
        foreach (var (kind, size, have, want) in needs)
        {
            var sold = packs.Where(k => k.Kind == kind && k.Size == size && k.Count is > 0).OrderByDescending(k => k.Count).ToList();
            string name = $"{(kind == PotionKind.Hp ? "Kırmızı" : "Mavi")} İksir ({BotEngine.PotionSizes[Math.Clamp(size, 0, 2)]})";
            if (sold.Count == 0)
            {
                log($"🧪 {name} bu dükkânda görülemedi; alınamadı.");
                couldntBuy?.Invoke(kind);
                continue;
            }
            int left = want - have, packsOf = 0;
            while (left > 0 && packsOf < MostPacks)
            {
                // The biggest pack not overshooting much (200 / 20 / 5).
                var pack = sold.FirstOrDefault(k => k.Count!.Value <= left + k.Count.Value / 2);
                if (pack.Count is not int n)
                    break;
                _buys.Enqueue((kind, pack.Middle, n));
                left -= n;
                packsOf++;
            }
            if (packsOf > 0)
            {
                _before[kind] = have;
                log($"🧪 {name} alınıyor: {have} var, {want} olacak ({packsOf} paket).");
            }
        }
        return _buys.Count > 0;
    }

    /// <summary>A potion still under the number set after counting (null: none): "can (HP) iksiri (480 / 500)".</summary>
    private string? StillShort()
    {
        if (potionNeeds?.Invoke() is not { Count: > 0 } needs)
            return null;
        foreach (var (kind, _, have, want) in needs)
            if ((potionsLeft?.Invoke(kind) ?? have) is int now && now < want)
                return $"{VisionPotionsName(kind)} ({now} / {want})";
        return null;
    }

    /// <summary>After buying, the pages counted again: what was bought told (none: couldn't). True: some were bought.</summary>
    private bool TellBought()
    {
        bool any = false;
        foreach (var (kind, before) in _before)
        {
            string name = VisionPotionsName(kind);
            if (potionsLeft?.Invoke(kind) is not int now)
                log($"🧪 {name} alındı (kaç tane olduğu okunamadı).");
            else if (now > before)
            {
                any = true;
                log($"🧪 {now - before} {name} alındı; şimdi {now} tane.");
            }
            else
            {
                log($"🧪 {name} alınamadı (yang yetmiyor ya da çanta dolu olabilir); 1 saat sadece bunun için satıcıya gidilmeyecek.");
                couldntBuy?.Invoke(kind);
            }
        }
        _before.Clear();
        return any;
    }

    private static string VisionPotionsName(PotionKind kind) => kind == PotionKind.Hp ? "can (HP) iksiri" : "mana (MP) iksiri";

    private int FirstPage(int from)
    {
        int page = from;
        while (page < ScreenInventory.Pages && pagesLocked[page])
            page++;
        return page;
    }

    private float[]? _print;
    private float[][] _prints = [];
    private static string Why(ItemVerdict v) => v.Why.IndexOf(": ", StringComparison.Ordinal) is int k and >= 0 ? v.Why[(k + 2)..] : v.Why;
    private readonly InventoryPageCheck _pageCheck = new();

    private void Answer(ScreenQuestion.Reading? read, TimeSpan now, BotProfile p, List<BotAction> actions)
    {
        var selling = read == null ? null : ScreenQuestion.Selling(read.Text);
        if (read == null || selling is not var (name, count, price))
        {
            log($"💰 Soru okunamadı{(read is { Text.Length: > 0 } ? $" (\"{read.Text}\")" : "")}; \"Hayır\" deniyor.");
            actions.Add(read?.No is Point no ? new ClickAction(no) : new KeyTapAction(p.Keys.CloseWindow));
            Go(Step.Pick, now, GoneShows);
            return;
        }
        // Only the bot's own slots are right-clicked: everything it picked up is sold (the user: "satılacak ya da
        // atılacak itemlerin hepsini satacak"), its potions kept (drunk).
        var verdict = VisionItems.Judge(name, p, market);
        // The seller's real price kept (the saved item data's is a guess for some).
        VisionPriceBook.Learn(verdict.Info?.Name ?? name, count, price);
        _soldName = verdict.Info?.Name ?? name;
        _price = price;
        _tall = verdict.Info is { } info && SekoBot.Memory.CharacterProgress.TwoSlots(info.Vnum);
        bool potion = VisionItems.IsPotion(verdict.Info);
        // Its picture learnt with the name the game wrote (known at once next time).
        if (verdict.Info is { } known && _prints.Length > 0)
            icons?.Learn(known.Name, _prints);
        // To be left in the bag (an event item…): not sold, its slot the user's from now on.
        if (verdict.Stay)
        {
            log($"💰 {_soldName} satılmadı: {Why(verdict)}.");
            release?.Invoke(_page, _row, _column, _tall);
            actions.Add(read.No is Point no3 ? new ClickAction(no3) : new KeyTapAction(p.Keys.CloseWindow));
            Go(Step.Pick, now, GoneShows);
            return;
        }
        if (potion || read.Yes is not Point yes)
        {
            log($"💰 {_soldName} satılmadı: {(potion ? "iksir, içilecek" : "\"Evet\" düğmesi okunamadı")}.");
            actions.Add(read.No is Point no2 ? new ClickAction(no2) : new KeyTapAction(p.Keys.CloseWindow));
            Go(Step.Pick, now, GoneShows);
            return;
        }
        actions.Add(new ClickAction(yes));
        Go(Step.Verify, now, GoneShows);
    }
}
