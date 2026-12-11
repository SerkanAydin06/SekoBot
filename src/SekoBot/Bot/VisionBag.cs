using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: the bag emptied by looking at it, the way a person does. The inventory (I) opened, each page shown
/// (its button). Only the slots the bot filled itself are looked at (the user's own items never: not even clicked).
/// Each item known by its picture (<see cref="VisionIconBook"/>, learnt before) is judged at once; one not known yet
/// is pointed at (its "new" glow goes) and looked at again, else clicked: the game opens its menu with its name, the
/// name read, the item judged (<see cref="VisionItems.Judge"/>) and its picture learnt. Every page looked at first,
/// then decided: too little room even after throwing (<see cref="BotEngine.SellBelowFree"/>): nothing thrown, the bot
/// goes to the seller (<see cref="SellInstead"/>); else the items to throw clicked again: "Yere At", the question
/// answered, the slot looked at again (empty: thrown). While trying the settings ("Deneme") nothing is thrown. Hit
/// meanwhile: the windows closed (Esc) and it is tried again later. Pure logic over the frames: the engine sends the actions.
/// </summary>
internal sealed class VisionBag(Func<BotProfile> profile, Action<string> log, Func<string, double?> market, Action<Frame, string>? keep = null,
    VisionPicked? picked = null, bool[]? pagesLocked = null, Action<string>? thrown = null,
    Action<int, bool[,], bool>? seen = null, Action<int, int, int, bool>? emptied = null, Func<int, int, int, bool>? botSlot = null, Action<int, int, int, bool>? judged = null,
    Action<int, Frame>? pageSeen = null, VisionIconBook? icons = null, Func<int, int, bool>? sellInstead = null,
    Action<int, int, int, bool>? release = null)
{
    private enum Step { Open, Tab, ReadPage, Look, Hovered, Away, AwaitMenu, AwaitName, Decide, ThrowTab, ThrowPick, Confirm, Verify, Close, CloseCheck }

    public static readonly TimeSpan Most = TimeSpan.FromMinutes(4);
    private static readonly TimeSpan WindowShows = TimeSpan.FromMilliseconds(1200), TabShows = TimeSpan.FromMilliseconds(600),
        MenuShows = TimeSpan.FromMilliseconds(450), MenuMost = TimeSpan.FromSeconds(2), NameMost = TimeSpan.FromSeconds(3),
        QuestionShows = TimeSpan.FromMilliseconds(700), QuestionMost = TimeSpan.FromSeconds(2.5), EnterAfter = TimeSpan.FromMilliseconds(400),
        EnterTakes = TimeSpan.FromMilliseconds(1200), GoneMost = TimeSpan.FromSeconds(3), GoneShows = TimeSpan.FromMilliseconds(900), HoverShows = TimeSpan.FromMilliseconds(450), AwayShows = TimeSpan.FromMilliseconds(500);

    private Step _step;
    private TimeSpan _started, _waitUntil, _stepSince;
    private int _page, _opens, _row, _column;
    /// <summary>The menu's name as it was when the item was clicked (null: no menu open then), and the picture of the
    /// item whose menu was read last.</summary>
    private int[]? _menuBefore;
    private float[]? _menuPrint;

    /// <summary>The page asked for surely shown before it is read (its button lit, its slots settled).</summary>
    private readonly InventoryPageCheck _pageCheck = new();
    private bool _throwPageChecked;

    private void MenuBeforeClick(Frame frame) => _menuBefore = ScreenItemMenu.Open(frame) ? ScreenItemMenu.NameSign(frame) : null;
    private readonly Queue<(int Row, int Column)> _cells = new();
    private Task<string>? _name;
    private ItemVerdict _verdict;
    private float[]? _print;
    /// <summary>The slot's prints a pixel off each way (<see cref="ScreenItemIcon.Prints"/>; the first is <see cref="_print"/>).</summary>
    private float[][] _prints = [];
    private bool _throwing;
    private readonly int[] _free = [-1, -1, -1, -1];
    private int _byPicture, _byName, _byMemory, _toSell, _thrown, _throwFails, _questionsKept, _clicks, _toStay;

    /// <summary>Items clicked for their names at most in one look only because their picture for the side panel isn't
    /// kept yet (each costs a few seconds; the rest at the next look).</summary>
    private const int PictureReadsMost = 12;

    /// <summary>Known by its picture, but its picture for the side panel not kept yet: its name read once more (the
    /// picture is kept only with a name read off its menu, read twice the same).</summary>
    private bool NeedsPicture(string name) => icons != null && _clicks < PictureReadsMost && icons.Picture(name) == null;

    /// <summary>What each slot held at the last look (its picture, verdict, name): the same picture there next time is
    /// not clicked again (the user: "bot hâlâ tüm itemlere bakıp duruyor").</summary>
    private readonly Dictionary<(int Page, int Row, int Column), (float[] Print, ItemVerdict Verdict, string Name, bool Tall)> _remembered = [];
    /// <summary>The name the item to throw now was judged by (the name read again before "Yere At" may be misread).</summary>
    private string _throwName = "";

    /// <summary>The bot's items to throw found on the pages (thrown once every page is looked at).</summary>
    private readonly List<(int Page, int Row, int Column, bool Tall, string Name, float[] Print)> _throws = [];
    private int _throwAt;
    /// <summary>The lower half of a tall item found above it: not looked at again.</summary>
    private readonly HashSet<(int, int, int)> _covered = [];
    /// <summary>Names already written as "would be thrown" (once each).</summary>
    private readonly HashSet<string> _toldDry = new(StringComparer.CurrentCultureIgnoreCase);
    /// <summary>Throwing failed again and again: not tried any more this run (only judged).</summary>
    private bool _throwingOff;

    public bool Active { get; private set; }
    /// <summary>Free slots of the 4 pages after the last look (-1: not known).</summary>
    public int Free => _free.Where((_, k) => pagesLocked?[k] != true).All(f => f >= 0) ? _free.Where(f => f > 0).Sum() : -1;
    public int Thrown => _thrown;
    /// <summary>The last look found too little room even after throwing: nothing thrown, the seller wanted.</summary>
    public bool SellInstead { get; private set; }

    public void Start(TimeSpan now)
    {
        Active = true;
        _started = _waitUntil = _stepSince = now;
        _step = Step.Open;
        _page = _opens = 0;
        _cells.Clear();
        _throws.Clear();
        _covered.Clear();
        _throwAt = 0;
        _name = null;
        _questionUp = null;
        _throwing = SellInstead = false;
        _byPicture = _byName = _byMemory = _toSell = _thrown = _clicks = _toStay = 0;
        Array.Fill(_free, -1);
    }

    /// <summary>Hit, or the bot stopped: the game's windows closed (Esc closes the menu and the inventory both).</summary>
    public List<BotAction> Abort(string why, bool blurredNow = false)
    {
        if (!Active)
            return [];
        Active = false;
        log($"🎒 Çantaya bakma yarıda bırakıldı ({why}); sonra yeniden bakılacak.");
        // The throw question open (the screen blurred by it; it was left open, the bot taking the character for dead):
        // "Hayır" first (only then: else the click would walk the character).
        if (blurredNow && _step is Step.Confirm or Step.Verify)
            return [new ClickAction(ScreenItemMenu.NoButton(_w, _h)), new KeyTapAction(profile().Keys.CloseWindow)];
        return [new KeyTapAction(profile().Keys.CloseWindow)];
    }

    private void Go(Step step, TimeSpan now, TimeSpan wait)
    {
        _step = step;
        _stepSince = now;
        _waitUntil = now + wait;
    }

    /// <summary>Where the pointer is put off the items: the window's title plate.</summary>
    private static Point Aside(int w, int h) => new(w - (int)Math.Round(215 * h / 1000.0), (int)Math.Round(170 * h / 1000.0));

    private bool Bots(int page, int row, int column) => botSlot == null || botSlot(page, row, column);

    public List<BotAction> Tick(Frame frame, TimeSpan now)
    {
        var actions = new List<BotAction>();
        if (!Active)
            return actions;
        if (now < _waitUntil)
            return actions;
        var p = profile();
        int w = frame.Width, h = frame.Height;
        (_w, _h) = (w, h);
        if (now - _started > Most && _step < Step.Close)
        {
            log($"🎒 Çantaya bakmak {Most.TotalMinutes:0} dakikayı geçti; kapatılıyor.");
            Go(Step.Close, now, TimeSpan.Zero);
        }
        switch (_step)
        {
            case Step.Open:
                if (ScreenInventory.Open(frame))
                {
                    Go(_throwing ? Step.ThrowTab : Step.Tab, now, TimeSpan.Zero);
                    break;
                }
                if (++_opens > 3)
                {
                    log("🎒 Envanter açılmadı (I tuşu); çantaya bakılamadı.");
                    Active = false;
                    break;
                }
                actions.Add(new KeyTapAction(p.Keys.Inventory));
                Go(Step.Open, now, WindowShows);
                break;
            case Step.Tab:
                actions.Add(new ClickAction(ScreenInventory.Tab(w, h, _page)));
                _pageCheck.Reset();
                Go(Step.ReadPage, now, TabShows);
                break;
            case Step.ReadPage:
                if (ScreenInventory.Open(frame))
                {
                    var shown = _pageCheck.Check(frame, _page, actions);
                    if (shown == InventoryPageCheck.Result.Wait)
                    {
                        _waitUntil = now + InventoryPageCheck.Again;
                        break;
                    }
                    if (shown == InventoryPageCheck.Result.Failed)
                    {
                        log($"🎒 Envanterin {_page + 1}. sayfası açılamadı ({InventoryPageCheck.MostClicks} kez basıldı); o sayfaya bu sefer bakılmadı.");
                        NextPage(now);
                        break;
                    }
                }
                ReadPage(frame, now);
                break;
            case Step.Look:
                Look(frame, now, actions);
                break;
            case Step.Hovered:
                // Pointed at (its glow goes): the pointer taken off it (it would cover the picture).
                actions.Add(new HoverAction(Aside(w, h)));
                Go(Step.Away, now, AwayShows);
                break;
            case Step.Away:
            {
                // Known by its picture now, else clicked for its name.
                _prints = ScreenItemIcon.Prints(frame, _row, _column);
                _print = _prints[0];
                icons?.Glimpse(_print, frame, _row, _column);
                if (Known(_print, now))
                    break;
                MenuBeforeClick(frame);
                _clicks++;
                actions.Add(new ClickAction(ScreenInventory.Middle(w, h, _row, _column)));
                Go(Step.AwaitMenu, now, MenuShows);
                break;
            }
            case Step.AwaitMenu:
                // Still the menu of the item before (it stands in the same place): its name would be taken for this
                // one's (seen: a necklace's name kept with an armour's picture). Waited for the new one.
                // The same kind of item as the one before (the same picture): the name is the same, read at once.
                if (ScreenItemMenu.Open(frame) && _menuBefore is { } before && ScreenItemMenu.SameName(before, ScreenItemMenu.NameSign(frame))
                    && !(_menuPrint is { } was && _print is { } cur && ScreenItemIcon.Apart(was, cur) <= ScreenItemIcon.Alike))
                {
                    if (now - _stepSince <= MenuMost)
                        break;
                    // Never changed: not read (nothing judged or learnt by another item's name).
                    _menuBefore = null;
                    if (_throwing)
                        log($"🗑 {Shown(_throwName)} atılamadı: tıklanınca menüsü değişmedi; geçildi.");
                    Go(_throwing ? Step.ThrowPick : Step.Look, now, TimeSpan.Zero);
                    break;
                }
                if (ScreenItemMenu.Open(frame))
                {
                    _menuBefore = null;
                    _menuPrint = _print;
                    var piece = ScreenItemMenu.Name(frame);
                    _name = Task.Run(() => Text.Read(piece));
                    Go(Step.AwaitName, now, TimeSpan.Zero);
                }
                else if (now - _stepSince > MenuMost)
                {
                    if (_throwing)
                        log($"🗑 {Shown(_throwName)} atılamadı: tıklanınca menüsü açılmadı; geçildi.");
                    Go(_throwing ? Step.ThrowPick : Step.Look, now, TimeSpan.Zero); // nothing opened: the next
                }
                break;
            case Step.AwaitName:
                if (_name is not { IsCompleted: true } task)
                {
                    if (now - _stepSince > NameMost)
                    {
                        if (_throwing)
                            log($"🗑 {Shown(_throwName)} atılamadı: menüdeki adı okunamadı; geçildi.");
                        Go(_throwing ? Step.ThrowPick : Step.Look, now, TimeSpan.Zero);
                    }
                    break;
                }
                // The upgrade read as the reader reads it ("+l", "+ü"): made digits again (seen: "Geniş kılıç+l" not known, kept).
                string read = task.IsCompletedSuccessfully ? ScreenGroundNames.Tidy(task.Result) : "";
                _name = null;
                if (read.Length < 3)
                {
                    if (_throwing)
                        log($"🗑 {Shown(_throwName)} atılamadı: menüdeki adı okunamadı; geçildi.");
                    Go(_throwing ? Step.ThrowPick : Step.Look, now, TimeSpan.Zero);
                    break;
                }
                if (_throwing)
                    ThrowJudged(read, now, p, actions);
                else
                    NameRead(read, now);
                break;
            case Step.Decide:
                Decide(now, p, actions);
                break;
            case Step.ThrowTab:
                actions.Add(new ClickAction(ScreenInventory.Tab(w, h, _page)));
                _pageCheck.Reset();
                _throwPageChecked = false;
                Go(Step.ThrowPick, now, TabShows);
                break;
            case Step.ThrowPick:
                if (!_throwPageChecked && ScreenInventory.Open(frame))
                {
                    var shown = _pageCheck.Check(frame, _page, actions);
                    if (shown == InventoryPageCheck.Result.Wait)
                    {
                        _waitUntil = now + InventoryPageCheck.Again;
                        break;
                    }
                    if (shown == InventoryPageCheck.Result.Failed)
                    {
                        log($"🎒 Envanterin {_page + 1}. sayfası açılamadı; atma bırakıldı.");
                        Finish(now, actions);
                        break;
                    }
                    _throwPageChecked = true;
                }
                ThrowPick(frame, now, actions);
                break;
            case Step.Confirm:
                // The question waited for (seen: Enter pressed too soon, before it was up, did nothing: "Evet" clicked
                // after it every time), then a moment more, then Enter.
                if (!ScreenBars.Blurred(frame))
                {
                    _questionUp = null;
                    if (now - _stepSince < QuestionMost)
                    {
                        _waitUntil = now + TimeSpan.FromMilliseconds(150);
                        break;
                    }
                    // Never asked: looked at as it is (thrown or not).
                    _yesClicked = true;
                    Go(Step.Verify, now, TimeSpan.Zero);
                    break;
                }
                if (_questionUp == null)
                {
                    _questionUp = now;
                    _waitUntil = now + EnterAfter;
                    break;
                }
                _questionUp = null;
                if (_questionsKept < 3)
                {
                    _questionsKept++;
                    keep?.Invoke(frame, "yere-at-sorusu");
                }
                actions.Add(new KeyTapAction(Keys.Enter));
                _yesClicked = false;
                Go(Step.Verify, now, EnterTakes);
                break;
            case Step.Verify:
                Verify(frame, now, actions);
                break;
            case Step.Close:
                actions.Add(new KeyTapAction(p.Keys.CloseWindow));
                Go(Step.CloseCheck, now, TabShows);
                break;
            case Step.CloseCheck:
                if (ScreenInventory.Open(frame))
                    actions.Add(new KeyTapAction(p.Keys.Inventory));
                Active = false;
                break;
        }
        return actions;
    }

    private void ReadPage(Frame frame, TimeSpan now)
    {
        if (ScreenInventory.Read(frame) is not { } empty)
        {
            Go(Step.Open, now, TimeSpan.Zero);
            return;
        }
        _free[_page] = ScreenInventory.Free(empty);
        pageSeen?.Invoke(_page, frame);
        _cells.Clear();
        bool pageLocked = pagesLocked != null && ScreenInventory.PageLocked(frame);
        seen?.Invoke(_page, empty, pageLocked);
        if (pageLocked)
        {
            pagesLocked![_page] = true;
            _free[_page] = 0;
            NextPage(now);
            return;
        }
        bool emptyKept = false;
        for (int r = 0; r < ScreenInventory.Rows; r++)
            for (int c = 0; c < ScreenInventory.Columns; c++)
            {
                if (empty[r, c])
                {
                    _remembered.Remove((_page, r, c));
                    if (!emptyKept)
                    {
                        ScreenItemIcon.SeenEmpty(frame, r, c);
                        emptyKept = true;
                    }
                    continue;
                }
                // Only the bot's own items (the user's never looked at, not even clicked).
                if (!ScreenInventory.Locked(frame, r, c) && Bots(_page, r, c))
                    _cells.Enqueue((r, c));
            }
        Go(Step.Look, now, TimeSpan.Zero);
    }

    /// <summary>The page's bot items in turn: known by their picture at once, else pointed at.</summary>
    private void Look(Frame frame, TimeSpan now, List<BotAction> actions)
    {
        while (_cells.Count > 0)
        {
            var (r, c) = _cells.Dequeue();
            if (_covered.Contains((_page, r, c)) || ScreenInventory.Empty(frame, r, c))
                continue;
            (_row, _column) = (r, c);
            _prints = ScreenItemIcon.Prints(frame, r, c);
            _print = _prints[0];
            if (Known(_print, now))
                return; // Known() went on to the next (Step.Look)
            // Not known as it shows (a new item glows): pointed at, looked at again.
            actions.Add(new HoverAction(ScreenInventory.Middle(_w, _h, r, c)));
            Go(Step.Hovered, now, HoverShows);
            return;
        }
        NextPage(now);
    }

    /// <summary>The item known by its picture (and its verdict the same for every upgrade of it): judged, on to the next.</summary>
    private bool Known(float[] print, TimeSpan now)
    {
        // The same picture in the same slot as at the last look: judged as then.
        if (_remembered.TryGetValue((_page, _row, _column), out var was) && ScreenItemIcon.Apart(was.Print, print) <= ScreenItemIcon.Alike
            && !NeedsPicture(was.Name))
        {
            _byMemory++;
            // Judged again by its name: the item list or the settings may have changed since (a "Tut" ticked).
            var again = VisionItems.Find(was.Name) != null ? VisionItems.Judge(was.Name, profile(), market)
                : VisionItems.JudgeBase(VisionIconBook.Base(was.Name), profile(), market) ?? was.Verdict;
            Judged(again, was.Name, was.Tall, print);
            Go(Step.Look, now, TimeSpan.Zero);
            return true;
        }
        if (icons?.Find(_prints.Length > 0 ? _prints : [print]) is not { } name || VisionItems.JudgeBase(name, profile(), market) is not { } verdict || NeedsPicture(name))
            return false;
        _byPicture++;
        var info = VisionItems.Find(name + "+0") ?? VisionItems.Find(name);
        Judged(verdict, name, info != null && SekoBot.Memory.CharacterProgress.TwoSlots(info.Vnum), print);
        Go(Step.Look, now, TimeSpan.Zero);
        return true;
    }

    /// <summary>A not known item's name read off its menu: judged, its picture learnt.</summary>
    private void NameRead(string read, TimeSpan now)
    {
        _byName++;
        var verdict = VisionItems.Judge(read, profile(), market);
        // Learnt only for a name found in the saved item data (a name read wrong isn't kept).
        if (verdict.Info is { } info && _prints.Length > 0)
            icons?.Learn(info.Name, _prints);
        Judged(verdict, verdict.Info?.Name ?? read, verdict.Info is { } i && SekoBot.Memory.CharacterProgress.TwoSlots(i.Vnum), _print ?? []);
        Go(Step.Look, now, TimeSpan.Zero);
    }

    private void Judged(ItemVerdict verdict, string name, bool tall, float[] print)
    {
        // To be left in the bag: the user's from now on (not thrown, not sold, not looked at again).
        if (verdict.Stay)
        {
            _toStay++;
            release?.Invoke(_page, _row, _column, tall);
            _remembered.Remove((_page, _row, _column));
            if (tall && _row + 1 < ScreenInventory.Rows)
                _covered.Add((_page, _row + 1, _column));
            return;
        }
        judged?.Invoke(_page, _row, _column, verdict.Throw);
        if (print.Length > 0)
            _remembered[(_page, _row, _column)] = (print, verdict, name, tall);
        if (tall && _row + 1 < ScreenInventory.Rows)
            _covered.Add((_page, _row + 1, _column));
        if (verdict.Throw)
            _throws.Add((_page, _row, _column, tall, name, print));
        else
            _toSell++;
    }

    private void NextPage(TimeSpan now)
    {
        do _page++;
        while (_page < ScreenInventory.Pages && pagesLocked?[_page] == true);
        Go(_page < ScreenInventory.Pages ? Step.Tab : Step.Decide, now, TimeSpan.Zero);
    }

    /// <summary>Every page looked at: thrown, or (too little room even then) the seller.</summary>
    private void Decide(TimeSpan now, BotProfile p, List<BotAction> actions)
    {
        int free = Free, room = _throws.Sum(t => t.Tall ? 2 : 1);
        log($"🎒 Çantaya bakıldı: {(free >= 0 ? $"{free} boş yer; " : "")}botun {_throws.Count + _toSell} eşyası: {_throws.Count} atılacak ({room} yer), {_toSell} satılacak " +
            $"({_byMemory} tanesi önceki bakıştan biliniyordu, {_byPicture} tanesi resminden tanındı, {_byName} tanesinin adı okundu)" +
            (_toStay > 0 ? $"; {_toStay} eşya tutuldu (artık dokunulmayacak)." : "."));
        if (free >= 0 && sellInstead?.Invoke(free, room) == true)
        {
            SellInstead = true;
            Finish(now, actions);
            return;
        }
        if (_throws.Count == 0)
        {
            Finish(now, actions);
            return;
        }
        if (!CanThrow(p))
        {
            foreach (var t in _throws)
                if (_toldDry.Add(t.Name))
                    log($"🗑 (deneme) Atılacaktı: {t.Name}.");
            Finish(now, actions);
            return;
        }
        // The throws page by page.
        _throws.Sort((a, b) => (a.Page, a.Row, a.Column).CompareTo((b.Page, b.Row, b.Column)));
        _throwing = true;
        _throwAt = 0;
        _page = _throws[0].Page;
        Go(Step.ThrowTab, now, TimeSpan.Zero);
    }

    private void Finish(TimeSpan now, List<BotAction> actions)
    {
        actions.Add(new ClickAction(ScreenInventory.Tab(_w, _h, 0)));
        Go(Step.Close, now, TabShows);
    }

    private static string Shown(string name) => name.Length > 0 ? name : "Eşya";

    private void ThrowPick(Frame frame, TimeSpan now, List<BotAction> actions)
    {
        // A window's blur still over the bag (the question just closed): nothing told by it (a slot may look other
        // than it is); looked at again.
        if (ScreenBars.Blurred(frame) && now - _stepSince < GoneMost)
        {
            _waitUntil = now + TimeSpan.FromMilliseconds(200);
            return;
        }
        while (_throwAt < _throws.Count)
        {
            var t = _throws[_throwAt];
            if (t.Page != _page)
            {
                _page = t.Page;
                Go(Step.ThrowTab, now, TimeSpan.Zero);
                return;
            }
            _throwAt++;
            if (ScreenInventory.Empty(frame, t.Row, t.Column))
            {
                // Told, not passed by quietly (seen: 8 to throw, 4 thrown, nothing said of the rest).
                log($"🗑 {Shown(t.Name)} atılacaktı ama yeri boş görünüyor; geçildi.");
                emptied?.Invoke(_page, t.Row, t.Column, t.Tall);
                continue;
            }
            (_row, _column, _print, _throwName) = (t.Row, t.Column, t.Print, t.Name);
            // This slot's prints (learnt under the name its menu tells): before, the last looked-at slot's stayed.
            _prints = [];
            MenuBeforeClick(frame);
            actions.Add(new ClickAction(ScreenInventory.Middle(_w, _h, t.Row, t.Column)));
            Go(Step.AwaitMenu, now, MenuShows);
            return;
        }
        log($"🎒 {_thrown} eşya atıldı.");
        Finish(now, actions);
    }

    private bool CanThrow(BotProfile p) => !p.VisionThrowDryRun && !_throwingOff;

    private string _readName = "";

    /// <summary>Its menu open to throw it: the name read judged again (only thrown when still to throw), then "Yere At".</summary>
    private void ThrowJudged(string read, TimeSpan now, BotProfile p, List<BotAction> actions)
    {
        _readName = read;
        _verdict = VisionItems.Judge(read, p, market);
        // The name read again not found in the item data (misread: "Kapları Plaka Zırh+D"): judged by the name it was
        // known by before (it was never thrown so: the bag stayed full).
        if (_verdict.Info == null && _throwName.Length > 0)
        {
            var before = VisionItems.Judge(_throwName, p, market);
            if (before.Info == null && !_throwName.Contains('+'))
                before = VisionItems.Judge(_throwName + "+0", p, market);
            if (before.Info != null)
                _verdict = before;
        }
        if (!_verdict.Throw)
        {
            // Known by its picture wrongly (or the upgrade makes it worth more): not thrown, sold.
            log($"🎒 {_verdict.Info?.Name ?? read} atılmadı: adı okununca {_verdict.Why}.");
            if (_verdict.Stay)
                release?.Invoke(_page, _row, _column, _verdict.Info is { } stayInfo && SekoBot.Memory.CharacterProgress.TwoSlots(stayInfo.Vnum));
            else
                judged?.Invoke(_page, _row, _column, false);
            if (_verdict.Info is { } info && _prints.Length > 0)
                icons?.Learn(info.Name, _prints);
            Go(Step.ThrowPick, now, TimeSpan.Zero);
            return;
        }
        actions.Add(new ClickAction(ScreenItemMenu.ThrowButton(_w, _h)));
        Go(Step.Confirm, now, QuestionShows);
    }

    private void Verify(Frame frame, TimeSpan now, List<BotAction> actions)
    {
        // The question still open (the screen blurred under it; seen: Enter doesn't answer it in this game): its "Evet" clicked.
        if (ScreenBars.Blurred(frame) && !_yesClicked)
        {
            _yesClicked = true;
            actions.Add(new ClickAction(ScreenItemMenu.YesButton(_w, _h)));
            Go(Step.Verify, now, GoneShows);
            return;
        }
        bool open = ScreenInventory.Open(frame);
        // The game empties the slot late at times, a window's blur may still lie over it: looked at again a while
        // before "not thrown".
        if ((ScreenBars.Blurred(frame) || open && !ScreenInventory.Empty(frame, _row, _column)) && now - _stepSince < GoneMost)
        {
            _waitUntil = now + TimeSpan.FromMilliseconds(300);
            return;
        }
        if (open && ScreenInventory.Empty(frame, _row, _column))
        {
            _thrown++;
            _throwFails = 0;
            _remembered.Remove((_page, _row, _column));
            picked?.Thrown(_verdict.Info?.Name ?? _readName);
            thrown?.Invoke(_verdict.Info?.Name ?? _readName);
            emptied?.Invoke(_page, _row, _column, _verdict.Info is { } info && SekoBot.Memory.CharacterProgress.TwoSlots(info.Vnum));
            log($"🗑 Atıldı: {_verdict.Why}.");
        }
        else
        {
            keep?.Invoke(frame, "atilamadi");
            log($"🗑 {_verdict.Info?.Name ?? "Eşya"} atılamadı (yerinde duruyor).");
            if (++_throwFails >= 2)
            {
                _throwingOff = true;
                log("🗑 Eşya atma iki kez olmadı; bu çalışmada artık atılmayacak.");
                Finish(now, actions);
                return;
            }
        }
        if (!open)
        {
            // The inventory closed meanwhile: opened again, on with the throws.
            _opens = 0;
            Go(Step.Open, now, TimeSpan.Zero);
            return;
        }
        Go(Step.ThrowPick, now, TimeSpan.Zero);
    }

    private int _w = 1558, _h = 1000;
    /// <summary>"Evet" clicked for the question shown now (Enter didn't answer it).</summary>
    private bool _yesClicked;
    /// <summary>When the throw question was first seen up (null: not yet).</summary>
    private TimeSpan? _questionUp;
}
