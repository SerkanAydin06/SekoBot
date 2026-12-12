using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: the HP / MP potions by the picture (never memory). How many there are: counted on each inventory page
/// the bot looks at (the start, the bag's look, the selling), less the ones drunk since. A potion key's quick slot
/// left empty (its stack used up): the inventory opened, the pages looked through for a potion of its kind, one dragged
/// onto the slot, the slot looked at again, the inventory closed. None anywhere: out of them (the trip to the seller
/// buys more). Pure logic over the frames: the engine sends the actions.
/// </summary>
internal sealed class VisionPotions(Func<BotProfile> profile, Action<string> log, bool[] pagesLocked)
{
    // ---- How many ----
    /// <summary>Each page's potions as last counted (null: not counted, or a number not read for sure).</summary>
    private readonly int?[] _hp = new int?[ScreenInventory.Pages], _mp = new int?[ScreenInventory.Pages];
    private readonly bool[] _counted = new bool[ScreenInventory.Pages];
    /// <summary>Drunk since the pages were counted (the key pressed with the potion on its slot).</summary>
    private int _hpDrunk, _mpDrunk;
    /// <summary>Drunk at all this run (only a potion used is bought: a character never drinking MP walks for none).</summary>
    public bool HpUsed { get; private set; }
    public bool MpUsed { get; private set; }

    /// <summary>A page looked at (the inventory open, that page shown): its potions counted.</summary>
    public void PageSeen(int page, Frame frame)
    {
        // With the shop open the game greys the bag's potions (not counted then: none would be seen).
        if (page is < 0 or >= ScreenInventory.Pages || !ScreenInventory.Open(frame) || ScreenShop.Open(frame))
            return;
        var (hp, mp) = ScreenPotions.InventoryPage(frame);
        // A number not read (a new stack's shimmer over it): the page's last count kept till a look reads it. None kept
        // (the first look): the stacks read counted, the one not read as none (2026-12-13: an item with red in it on the
        // second page taken for a potion with no number; the potions never known, none bought at the shop with 100 left).
        var (hpLeast, mpLeast) = hp == null && _hp[page] == null || mp == null && _mp[page] == null
            ? ScreenPotions.InventoryPage(frame, null, true) : (null, null);
        (_hp[page], _mp[page], _counted[page]) = (hp ?? _hp[page] ?? hpLeast, mp ?? _mp[page] ?? mpLeast, true);
        // The pages are looked at from the first: counted from there on.
        if (page == FirstPage(0))
            _hpDrunk = _mpDrunk = 0;
    }

    /// <summary>The key was pressed (its potion drunk if one is on the slot).</summary>
    public void Drunk(PotionKind kind)
    {
        if (kind == PotionKind.Hp)
        {
            _hpDrunk++;
            HpUsed = true;
        }
        else if (kind == PotionKind.Mp)
        {
            _mpDrunk++;
            MpUsed = true;
        }
    }

    /// <summary>How many of a kind are left by the last count (null: not known for sure).</summary>
    public int? Left(PotionKind kind)
    {
        var pages = kind == PotionKind.Hp ? _hp : _mp;
        int sum = 0;
        for (int k = 0; k < ScreenInventory.Pages; k++)
        {
            if (pagesLocked[k])
                continue;
            if (!_counted[k] || pages[k] is not int n)
                return null;
            sum += n;
        }
        return Math.Max(0, sum - (kind == PotionKind.Hp ? _hpDrunk : _mpDrunk));
    }

    /// <summary>None of a kind found on any page (the slot's refill looked through them all).</summary>
    public void NoneLeft(PotionKind kind)
    {
        var pages = kind == PotionKind.Hp ? _hp : _mp;
        for (int k = 0; k < ScreenInventory.Pages; k++)
        {
            pages[k] = 0;
            _counted[k] = true;
        }
        if (kind == PotionKind.Hp)
            _hpDrunk = 0;
        else
            _mpDrunk = 0;
    }

    /// <summary>The quick slot (0: key 1) a potion key is on (null: not a key 1–5).</summary>
    public static int? SlotOf(Keys key) => key is >= Keys.D1 and <= Keys.D5 ? key - Keys.D1 : null;

    // ---- The quick slot refilled ----
    private enum Step { Open, Tab, Find, Drag, Check, Close, CloseCheck }
    private static readonly TimeSpan WindowShows = TimeSpan.FromMilliseconds(1200), TabShows = TimeSpan.FromMilliseconds(600),
        DragShows = TimeSpan.FromMilliseconds(1200), Most = TimeSpan.FromSeconds(40);
    private Step _step;
    private TimeSpan _started, _waitUntil;
    private int _page, _opens, _drags, _closes, _slot;
    private PotionKind _kind;
    private (int Row, int Column) _cell;
    private bool _wasOpen;
    private readonly InventoryPageCheck _pageCheck = new();

    public bool Active { get; private set; }
    /// <summary>The last refill found none of the kind anywhere.</summary>
    public bool FoundNone { get; private set; }

    public void Start(TimeSpan now, PotionKind kind, int slot, bool inventoryOpen)
    {
        Active = true;
        FoundNone = false;
        _kind = kind;
        _slot = slot;
        _started = _waitUntil = now;
        _page = FirstPage(0);
        _opens = _drags = _closes = 0;
        _wasOpen = inventoryOpen;
        _step = Step.Open;
        log($"🧪 {Name(kind)} tuşunun yeri ({slot + 1}) boş; envanterden iksir sürüklenip konuyor.");
    }

    public static string Name(PotionKind kind) => kind == PotionKind.Hp ? "Can (HP) iksiri" : "Mana (MP) iksiri";

    /// <summary>The bot stopped: nothing more pressed (the inventory left as it is).</summary>
    public void Reset() => Active = false;

    private void Go(Step step, TimeSpan now, TimeSpan wait)
    {
        _step = step;
        _waitUntil = now + wait;
    }

    private int FirstPage(int from)
    {
        int page = from;
        while (page < ScreenInventory.Pages && pagesLocked[page])
            page++;
        return page;
    }

    public List<BotAction> Tick(Frame frame, TimeSpan now)
    {
        var actions = new List<BotAction>();
        if (!Active || now < _waitUntil)
            return actions;
        var p = profile();
        int w = frame.Width, h = frame.Height;
        if (now - _started > Most && _step < Step.Close)
        {
            log("🧪 İksiri yerine koymak çok uzun sürdü; bırakıldı.");
            Go(Step.Close, now, TimeSpan.Zero);
        }
        switch (_step)
        {
            case Step.Open:
                if (ScreenInventory.Open(frame))
                {
                    Go(Step.Tab, now, TimeSpan.Zero);
                    break;
                }
                if (++_opens > 3)
                {
                    log("🧪 Envanter açılmadı (I tuşu); iksir yerine konamadı.");
                    Active = false;
                    break;
                }
                actions.Add(new KeyTapAction(p.Keys.Inventory));
                Go(Step.Open, now, WindowShows);
                break;
            case Step.Tab:
                if (_page >= ScreenInventory.Pages)
                {
                    // Looked through every page: none of the kind.
                    FoundNone = true;
                    NoneLeft(_kind);
                    log($"🧪 Çantada hiç {Name(_kind)} kalmadı.");
                    Go(Step.Close, now, TimeSpan.Zero);
                    break;
                }
                actions.Add(new ClickAction(ScreenInventory.Tab(w, h, _page)));
                _pageCheck.Reset();
                Go(Step.Find, now, TabShows);
                break;
            case Step.Find:
                if (!ScreenInventory.Open(frame))
                {
                    Go(Step.Open, now, TimeSpan.Zero);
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
                    _page = FirstPage(_page + 1);
                    Go(Step.Tab, now, TimeSpan.Zero);
                    break;
                }
                PageSeen(_page, frame);
                if (ScreenPotions.FindInInventory(frame, _kind) is not { } cell)
                {
                    _page = FirstPage(_page + 1);
                    Go(Step.Tab, now, TimeSpan.Zero);
                    break;
                }
                _cell = cell;
                Go(Step.Drag, now, TimeSpan.Zero);
                break;
            case Step.Drag:
                if (++_drags > 2)
                {
                    log($"🧪 {Name(_kind)} {_slot + 1} numaralı yere iki kez sürüklendi ama yerinde görünmüyor; bırakıldı.");
                    Go(Step.Close, now, TimeSpan.Zero);
                    break;
                }
                actions.Add(new MouseDragAction(ScreenInventory.Middle(w, h, _cell.Row, _cell.Column), ScreenPotions.QuickMiddle(w, h, _slot)));
                Go(Step.Check, now, DragShows);
                break;
            case Step.Check:
                // A question (the potion let go off the slot: "throw it?"): not answered yes — closed, no more tried.
                if (ScreenBars.Blurred(frame))
                {
                    log("🧪 İksir sürüklenirken oyun bir soru sordu; kapatıldı (hiçbir şey atılmadı), bırakıldı.");
                    actions.Add(new KeyTapAction(p.Keys.CloseWindow));
                    Go(Step.Close, now, DragShows);
                    break;
                }
                if (ScreenPotions.Quick(frame, _slot) == _kind)
                {
                    log($"🧪 {Name(_kind)} {_slot + 1} numaralı yere kondu.");
                    Go(Step.Close, now, TimeSpan.Zero);
                }
                else
                    Go(Step.Drag, now, TimeSpan.Zero);
                break;
            case Step.Close:
                // Back to the first page; closed with its key unless it was open before.
                if (ScreenInventory.Open(frame))
                {
                    if (_page != 0)
                        actions.Add(new ClickAction(ScreenInventory.Tab(w, h, 0)));
                    if (!_wasOpen)
                        actions.Add(new KeyTapAction(p.Keys.Inventory));
                }
                Go(Step.CloseCheck, now, TabShows);
                break;
            case Step.CloseCheck:
                if (!_wasOpen && ScreenInventory.Open(frame) && ++_closes <= 2)
                {
                    actions.Add(new KeyTapAction(p.Keys.Inventory));
                    Go(Step.CloseCheck, now, TabShows);
                    break;
                }
                Active = false;
                break;
        }
        return actions;
    }
}
