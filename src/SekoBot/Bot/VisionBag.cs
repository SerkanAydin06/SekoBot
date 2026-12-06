using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: the bag emptied by looking at it, the way a person does. The inventory (I) opened, each page shown
/// (its button), each slot with an item clicked: the game opens the item's menu with its name, the name read and the
/// item judged (<see cref="VisionItems.Judge"/>: the saved item data, the market prices, the mode's own settings).
/// To throw: "Yere At" in the menu, the question answered with Enter, the slot looked at again (empty: thrown).
/// While trying the settings ("Deneme") nothing is clicked in the menu: only written what would be thrown.
/// An item already looked at is known again by its slot's picture (not clicked again). Hit meanwhile: the windows
/// closed (Esc) and it is tried again later. Pure logic over the frames: the engine sends the actions.
/// </summary>
internal sealed class VisionBag(Func<BotProfile> profile, Action<string> log, Func<string, double?> market, Action<Frame, string>? keep = null,
    VisionPicked? picked = null, bool[]? pagesLocked = null, Action<string>? thrown = null,
    Action<int, bool[,], bool>? seen = null, Action<int, int, int, bool>? emptied = null, Func<int, int, int, bool>? botSlot = null, Action<int, int, int, bool>? judged = null,
    Action<int, Frame>? pageSeen = null)
{
    private enum Step { Open, Tab, ReadPage, Pick, AwaitMenu, AwaitName, Confirm, Verify, Close, CloseCheck }

    public static readonly TimeSpan Most = TimeSpan.FromMinutes(4);
    private static readonly TimeSpan WindowShows = TimeSpan.FromMilliseconds(1200), TabShows = TimeSpan.FromMilliseconds(600),
        MenuShows = TimeSpan.FromMilliseconds(450), MenuMost = TimeSpan.FromSeconds(2), NameMost = TimeSpan.FromSeconds(3),
        QuestionShows = TimeSpan.FromMilliseconds(700), GoneShows = TimeSpan.FromMilliseconds(900);

    private Step _step;
    private TimeSpan _started, _waitUntil, _stepSince;
    private int _page, _opens, _row, _column;
    private readonly Queue<(int Row, int Column)> _cells = new();
    private Task<string>? _name;
    private ItemVerdict _verdict;
    private double[]? _picture;
    private readonly int[] _free = [-1, -1, -1, -1];
    private int _looked, _toThrow, _thrown, _throwFails, _questionsKept;

    /// <summary>Items seen (by their slot's picture): their verdict, not clicked again this run of the bot.</summary>
    private readonly List<(double[] Picture, ItemVerdict Verdict)> _known = [];
    /// <summary>Names already written as "would be thrown" (once each).</summary>
    private readonly HashSet<string> _toldDry = new(StringComparer.CurrentCultureIgnoreCase);
    /// <summary>Throwing failed again and again: not tried any more this run (only judged).</summary>
    private bool _throwingOff;

    public bool Active { get; private set; }
    /// <summary>Free slots of the 4 pages after the last look (-1: not known).</summary>
    public int Free => _free.Where((_, k) => pagesLocked?[k] != true).All(f => f >= 0) ? _free.Where(f => f > 0).Sum() : -1;
    public int Thrown => _thrown;

    public void Start(TimeSpan now)
    {
        Active = true;
        _started = _waitUntil = _stepSince = now;
        _step = Step.Open;
        _page = _opens = 0;
        _cells.Clear();
        _name = null;
        _looked = _toThrow = _thrown = 0;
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
                    Go(Step.Tab, now, TimeSpan.Zero);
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
                Go(Step.ReadPage, now, TabShows);
                break;
            case Step.ReadPage:
                if (ScreenInventory.Read(frame) is not { } empty)
                {
                    Go(Step.Open, now, TimeSpan.Zero);
                    break;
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
                    Go(Step.Pick, now, TimeSpan.Zero); // nothing in it: the next page
                    break;
                }
                for (int r = 0; r < ScreenInventory.Rows; r++)
                    for (int c = 0; c < ScreenInventory.Columns; c++)
                        if (!empty[r, c] && !ScreenInventory.Locked(frame, r, c))
                            _cells.Enqueue((r, c));
                Go(Step.Pick, now, TimeSpan.Zero);
                break;
            case Step.Pick:
                Pick(frame, now, p, actions);
                break;
            case Step.AwaitMenu:
                if (ScreenItemMenu.Open(frame))
                {
                    var piece = ScreenItemMenu.Name(frame);
                    _name = Task.Run(() => Text.Read(piece));
                    Go(Step.AwaitName, now, TimeSpan.Zero);
                }
                else if (now - _stepSince > MenuMost)
                    Go(Step.Pick, now, TimeSpan.Zero); // nothing opened (an empty part of a big item): the next
                break;
            case Step.AwaitName:
                if (_name is not { IsCompleted: true } task)
                {
                    if (now - _stepSince > NameMost)
                        Go(Step.Pick, now, TimeSpan.Zero);
                    break;
                }
                string read = task.IsCompletedSuccessfully ? task.Result.Trim() : "";
                _name = null;
                if (read.Length < 3)
                {
                    Go(Step.Pick, now, TimeSpan.Zero);
                    break;
                }
                Judged(read, now, p, actions);
                break;
            case Step.Confirm:
                if (_questionsKept < 3)
                {
                    _questionsKept++;
                    keep?.Invoke(frame, "yere-at-sorusu");
                }
                actions.Add(new KeyTapAction(Keys.Enter));
                _yesClicked = false;
                Go(Step.Verify, now, GoneShows);
                break;
            case Step.Verify:
                // The question still open (the screen blurred under it; seen: Enter doesn't answer it in this game):
                // its "Evet" clicked.
                if (ScreenBars.Blurred(frame) && !_yesClicked)
                {
                    _yesClicked = true;
                    log("🗑 Enter soruyu kapatmadı; \"Evet\" düğmesine tıklanıyor.");
                    actions.Add(new ClickAction(ScreenItemMenu.YesButton(w, h)));
                    Go(Step.Verify, now, GoneShows);
                    break;
                }
                bool open = ScreenInventory.Open(frame);
                if (open && ScreenInventory.Empty(frame, _row, _column))
                {
                    _thrown++;
                    _throwFails = 0;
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
                        log("🗑 Eşya atma iki kez olmadı; bu çalışmada artık atılmayacak (sadece log'a yazılacak).");
                    }
                }
                if (!open)
                {
                    // The inventory closed meanwhile: opened again, the same page read again.
                    _opens = 0;
                    _cells.Clear();
                    Go(Step.Open, now, TimeSpan.Zero);
                    break;
                }
                Go(Step.Pick, now, TimeSpan.Zero);
                break;
            case Step.Close:
                actions.Add(new KeyTapAction(p.Keys.CloseWindow));
                Go(Step.CloseCheck, now, TabShows);
                break;
            case Step.CloseCheck:
                if (ScreenInventory.Open(frame))
                    actions.Add(new KeyTapAction(p.Keys.Inventory));
                Active = false;
                bool dry = p.VisionThrowDryRun || _throwingOff;
                log($"🎒 Çantaya bakıldı: {(Free >= 0 ? $"{Free} boş yer, " : "")}{_looked} eşyanın adı okundu; " +
                    (dry ? $"{_toThrow} eşya atılacaktı (deneme: hiçbir şey atılmadı)." : $"{_thrown} eşya atıldı."));
                break;
        }
        return actions;
    }

    private void Pick(Frame frame, TimeSpan now, BotProfile p, List<BotAction> actions)
    {
        int w = frame.Width, h = frame.Height;
        while (_cells.Count > 0)
        {
            var (r, c) = _cells.Dequeue();
            if (ScreenInventory.Empty(frame, r, c))
                continue;
            var picture = ScreenInventory.Picture(frame, r, c);
            var known = _known.FirstOrDefault(k => ScreenInventory.Same(k.Picture, picture));
            if (known.Picture != null && !(known.Verdict.Throw && CanThrow(p)))
            {
                if (known.Verdict.Throw)
                    _toThrow++;
                continue;
            }
            (_row, _column, _picture) = (r, c, picture);
            actions.Add(new ClickAction(ScreenInventory.Middle(w, h, r, c)));
            Go(Step.AwaitMenu, now, MenuShows);
            return;
        }
        // This page done: the next one, or closed.
        // Pages found locked (not opened yet) are not looked at.
        do _page++;
        while (_page < ScreenInventory.Pages && pagesLocked?[_page] == true);
        if (_page < ScreenInventory.Pages)
            Go(Step.Tab, now, TimeSpan.Zero);
        else
        {
            actions.Add(new ClickAction(ScreenInventory.Tab(w, h, 0)));
            Go(Step.Close, now, TabShows);
        }
    }

    private bool CanThrow(BotProfile p) => !p.VisionThrowDryRun && !_throwingOff;

    private string _readName = "";

    private void Judged(string read, TimeSpan now, BotProfile p, List<BotAction> actions)
    {
        _looked++;
        _readName = read;
        _verdict = VisionItems.Judge(read, p, market);
        // Only what the bot picked up itself is thrown (the user's own items never: the slot the bot put it in, by the
        // bag's map; a stack the bot only added to isn't its own): not kept as known, as the bot may pick one later.
        bool bots = botSlot != null ? botSlot(_page, _row, _column) : picked == null || picked.Count(read) > 0;
        if (bots)
            judged?.Invoke(_page, _row, _column, _verdict.Throw);
        if (_verdict.Throw && !bots)
        {
            _verdict = _verdict with { Throw = false, Why = $"{_verdict.Info?.Name ?? read}: bot toplamadı, dokunulmuyor" };
            Go(Step.Pick, now, TimeSpan.Zero);
            return;
        }
        if (_picture != null && !_known.Any(k => ScreenInventory.Same(k.Picture, _picture)))
            _known.Add((_picture, _verdict));
        if (!_verdict.Throw)
        {
            Go(Step.Pick, now, TimeSpan.Zero);
            return;
        }
        _toThrow++;
        if (!CanThrow(p))
        {
            if (_toldDry.Add(_verdict.Info?.Name ?? read))
                log($"🗑 (deneme) Atılacaktı: {_verdict.Why}.");
            Go(Step.Pick, now, TimeSpan.Zero);
            return;
        }
        actions.Add(new ClickAction(ScreenItemMenu.ThrowButton(_w, _h)));
        Go(Step.Confirm, now, QuestionShows);
    }

    private int _w = 1558, _h = 1000;
    /// <summary>"Evet" clicked for the question shown now (Enter didn't answer it).</summary>
    private bool _yesClicked;
}
