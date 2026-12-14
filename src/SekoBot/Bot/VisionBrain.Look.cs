using SekoBot.Config;

namespace SekoBot.Bot;

/// <summary>
/// The character window (C: name, level, EXP) and the inventory (I: free slots, items) looked at in a calm moment:
/// no mob hitting, none targeted, nothing being picked up. Each window opened, its picture taken, closed again.
/// For now the pictures are kept (to learn where the game draws what); reading them comes next.
/// </summary>
internal sealed partial class VisionBrain
{
    /// <summary>First look this long after the start, then this often.</summary>
    internal static readonly TimeSpan LookFirst = TimeSpan.FromSeconds(40), LookEvery = TimeSpan.FromMinutes(10);
    /// <summary>A window is shown this long after its key before its picture is taken.</summary>
    internal static readonly TimeSpan WindowShows = TimeSpan.FromMilliseconds(1500), WindowGoes = TimeSpan.FromMilliseconds(800);

    /// <summary>The look's steps still to do: what each sends, then how long it waits.</summary>
    private readonly Queue<(Func<VisionView, int, int, List<BotAction>> Act, TimeSpan Wait)> _lookSteps = new();
    /// <summary>The window open now (closed with this key if the look is broken off).</summary>
    private Keys? _lookOpen;
    private TimeSpan _lookNext, _lookWait;

    /// <summary>Whether an inventory page is known to be locked (not opened yet).</summary>
    public Func<int, bool>? PageLocked { get; init; }

    /// <summary>A window of the game opened by the bot itself (not to be closed as an advert).</summary>
    public bool Looking => LookBusy || _expStep > 0;
    private bool LookBusy => _lookSteps.Count > 0 || _lookOpen != null;

    // ── The EXP looked at once a minute (the user: "dakikada bir, kısa süreli c tuşu ile expe bak") ──

    /// <summary>The character window opened this often for its EXP (a moment: opened, its picture, closed).</summary>
    internal static readonly TimeSpan ExpEvery = TimeSpan.FromMinutes(1);
    /// <summary>Looked at once a minute (the engine reads the picture).</summary>
    public bool PeekExp { get; init; }
    private int _expStep;
    private TimeSpan _expNext, _expAt;

    /// <summary>The EXP's look this tick: C pressed, its picture taken a moment later, C again. Fighting goes on.</summary>
    private void ExpPeek(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions, double hp)
    {
        switch (_expStep)
        {
            case 0:
                if (!PeekExp || now < _expNext || _start != StartStep.Done || _trip != null || LookBusy || _returning || _lastItem != null
                    || hp < 0.5 || view.Inventory || _dead)
                    return;
                actions.Add(new KeyTapAction(p.Keys.Character));
                (_expStep, _expAt) = (1, now);
                return;
            case 1:
                if (now - _expAt < TimeSpan.FromMilliseconds(900))
                    return;
                actions.Add(new ShotAction("karakter-penceresi-exp"));
                (_expStep, _expAt) = (2, now);
                return;
            default:
                if (now - _expAt < TimeSpan.FromMilliseconds(100))
                    return;
                actions.Add(new KeyTapAction(p.Keys.Character));
                _expStep = 0;
                _expNext = now + ExpEvery;
                return;
        }
    }

    private void ResetLook(TimeSpan now)
    {
        _lookSteps.Clear();
        _lookOpen = null;
        _lookNext = now + LookFirst;
    }

    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(700);
    /// <summary>After a page's button clicked twice and the mouse taken off: the picture taken this much later (the card's
    /// mouse takes ~0.4 s a move; 2026-12-12 00:45 the picture showed the mouse still on the button, the page before lit).</summary>
    internal static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(1500);

    /// <summary>The steps of a look: the character window, then the inventory's pages, an item pointed at and clicked
    /// (its name shows, its menu opens: pictures kept to learn them; the menu closed with Esc, nothing done with it).</summary>
    private void PlanLook(BotProfile p)
    {
        var k = p.Keys;
        void Step(Func<VisionView, int, int, List<BotAction>> act, TimeSpan wait) => _lookSteps.Enqueue((act, wait));
        Step((_, _, _) => { _lookOpen = k.Character; return [new KeyTapAction(k.Character)]; }, WindowShows);
        // Two pictures a moment apart: the second read if the first can't be (a damage number fell over the window).
        Step((_, _, _) => [new ShotAction("karakter-penceresi-1")], Short);
        Step((_, _, _) => { _lookOpen = null; return [new ShotAction("karakter-penceresi-2"), new KeyTapAction(k.Character)]; }, WindowGoes);
        // The inventory opened (unless it already is: the key opens and closes it).
        Step((v, _, _) => { _lookOpen = k.Inventory; return v.Inventory ? [] : [new KeyTapAction(k.Inventory)]; }, WindowShows);
        // The first page's tab clicked first: the game opens the page last shown (seen: page II read as page I, its
        // 45 free places and no potions taken for the first page's; a potion trip started with potions in the bag).
        // Clicked twice (2026-12-11 22:58: one click on I missed, the mouse not there yet; page II read as page I).
        // The mouse then taken off the window: left over an item it opens its card over the slots (2026-12-11 23:13: a blue
        // potion's card over three columns, read wrong).
        Step((_, w, h) => [new ClickAction(Vision.ScreenInventory.Tab(w, h, 0))], Short);
        Step((v, w, h) => [new ClickAction(Vision.ScreenInventory.Tab(w, h, 0)), new HoverAction(Aside(v.State))], Settle);
        Step((_, _, _) => [new ShotAction("envanter")], TimeSpan.Zero);
        for (int page = 1; page < Vision.ScreenInventory.Pages; page++)
        {
            int pg = page;
            // A page found locked (the 3rd and 4th need an upgrade): not looked at.
            if (PageLocked?.Invoke(pg) == true)
                continue;
            Step((_, w, h) => [new ClickAction(Vision.ScreenInventory.Tab(w, h, pg))], Short);
            Step((v, w, h) => [new ClickAction(Vision.ScreenInventory.Tab(w, h, pg)), new HoverAction(Aside(v.State))], Settle);
            Step((_, _, _) => [new ShotAction("envanter-" + (pg + 1))], TimeSpan.Zero);
        }
        Step((_, w, h) => [new ClickAction(Vision.ScreenInventory.Tab(w, h, 0))], Short);
        Step((v, _, _) => { _lookOpen = null; return v.Inventory ? [new KeyTapAction(k.Inventory)] : []; }, WindowGoes);
    }

    /// <summary>A mob's name near the character (it may come at it while a window is open).</summary>
    private static bool MobClose(VisionView view)
    {
        var me = Stands(view.State);
        double most = view.State.Height * 0.25;
        return view.Mobs.Any(m => Math.Abs(m.Body.X - me.X) < most && Math.Abs(m.Body.Y - me.Y) < most);
    }

    /// <summary>Nothing going on (no mob hitting, none targeted or near, nothing being picked up): the game's windows
    /// may be opened. Set each tick.</summary>
    public bool Calm { get; private set; }

    /// <summary>Something else uses the game a while (the bag being emptied): the keys let go.</summary>
    public void Pause(List<BotAction> actions) => Release(actions, profile());

    /// <param name="force">Looked at now, calm or not (back up after dying, waiting for the HP).</param>
    private bool Look(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions, bool hit, bool force = false)
    {
        // At the start a mob's bar may show from before (selected earlier, nothing hitting): only the HP going down counts.
        Calm = !hit && (_start == StartStep.Look || !view.State.HasTarget) && !_attackHeld && _pull != PullState.Pulling && _lastItem == null
               // An important item kept in mind: gone for first (the bag full: emptied first, it is kept in mind).
               && (_wanted.Count == 0 || view.BagFull)
               && Phase is BotPhase.Searching or BotPhase.Moving or BotPhase.Turning
               && (_start == StartStep.Look || !MobClose(view));
        if (!LookBusy)
        {
            if (_expStep > 0)
                return false;
            bool calm = Calm;
            if (!force && (now < _lookNext || !calm))
                return false;
            Release(actions, p);
            PlanLook(p);
            _lookWait = now;
            // The look opens the character window too (its EXP read): the minute's EXP look not done right after it
            // (seen: C, I, then C again a few seconds later for the same EXP).
            if (_expNext < now + ExpEvery)
                _expNext = now + ExpEvery;
        }
        Release(actions, p);
        // Hit meanwhile: the window closed, looked at again later.
        if (hit && !force)
        {
            // Closed by its own key (Esc with nothing open opened the game's Esc menu: seen 2026-12-06).
            if (_lookOpen is Keys open && (open != p.Keys.Inventory || view.Inventory))
                actions.Add(new KeyTapAction(open));
            _lookSteps.Clear();
            _lookOpen = null;
            _lookNext = now + TimeSpan.FromMinutes(1);
            return false;
        }
        if (now < _lookWait)
            return true;
        if (_lookSteps.Count == 0)
        {
            _lookNext = now + LookEvery;
            _lookedAt = now;
            return false;
        }
        var (act, wait) = _lookSteps.Dequeue();
        actions.AddRange(act(view, view.State.Width, view.State.Height));
        _lookWait = now + wait;
        if (_lookSteps.Count == 0 && _lookOpen == null)
        {
            _lookNext = now + LookEvery;
            _lookedAt = now + wait;
        }
        return true;
    }

    /// <summary>When a look was last finished (its windows closed).</summary>
    private TimeSpan _lookedAt = TimeSpan.FromDays(-1);

    internal enum StartStep { Look, Map, Buff, Done }

    /// <summary>The start's steps (the user: "önce c ile bilgileri alacak sonra envanteri açıp envanter kontrolü yapacak,
    /// kaç adet potu var onlara da bakacak. sonra m ile haritada nerede olduğuna bakacak farm yerini öğrenmek için.
    /// Sonra farma başlayacak"; the buffs pressed just before the farm).</summary>
    private StartStep _start = StartStep.Done;
    private TimeSpan _startBuffSince;
    internal StartStep Starting => _start;
    /// <summary>After C and I the M map looked at (by the engine: <see cref="MapLooked"/> says it is done).</summary>
    internal bool LookMapAtStart { get; init; }
    private TimeSpan _startMapSince;
    /// <summary>The M map step waited for at most this long (the engine gives up sooner).</summary>
    internal static readonly TimeSpan StartMapMost = TimeSpan.FromSeconds(30);

    /// <summary>The engine is done with the start's M map look (or gave it up): on to the buffs.</summary>
    public void MapLooked()
    {
        if (_start == StartStep.Map)
            _start = StartStep.Buff;
    }

    /// <summary>C and I looked at: the M map next (when wanted), else the buffs.</summary>
    private void AfterLook(TimeSpan now)
    {
        _start = LookMapAtStart ? StartStep.Map : StartStep.Buff;
        _startMapSince = _startBuffSince = now;
    }

    /// <summary>The buffs waited for at the start at most this long (their picture at the top left).</summary>
    internal static readonly TimeSpan StartBuffMost = TimeSpan.FromSeconds(6);

    /// <summary>The start's steps this tick (true: busy with them). A mob hitting: fought first, then on.</summary>
    private bool StartSteps(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions, bool hit)
    {
        // The windows looked at: on to the buffs, hit or not (pressed while fighting too).
        if (_start == StartStep.Look && !LookBusy && _lookedAt >= _startedAt && now >= _lookedAt)
        {
            AfterLook(now);
            if (!hit)
            {
                Release(actions, p);
                return true; // the skills known by their picture next tick (not looked at while the windows were)
            }
        }
        // Hit (the HP going down; a mob's bar left selected from before doesn't count): fought first, then on.
        if (hit)
        {
            if (LookBusy)
                Look(view, now, p, actions, hit: true); // the windows closed
            _lookNext = now;
            // LookBusy at the M map: given up (the engine closes it), fought.
            if (_start == StartStep.Map)
            {
                _start = StartStep.Buff;
                _startBuffSince = now;
            }
            if (_start == StartStep.Buff && now - _startBuffSince >= StartBuffMost)
            {
                _start = StartStep.Done;
                actions.Add(new NoteAction("🚀 Başlangıç tamam (pencerelere bakıldı, buff'lar savaşırken basıldı); farma devam ediliyor."));
            }
            return false;
        }
        if (_start == StartStep.Look)
        {
            if (!LookBusy && _lookedAt >= _startedAt)
            {
                // Its windows closing: waited a moment, then the buffs.
                if (now < _lookedAt)
                    return true;
                AfterLook(now);
                Release(actions, p);
                return true; // the skills known by their picture next tick (not looked at while the windows were)
            }
            else
            {
                bool was = LookBusy;
                if (!was)
                    _lookNext = now;
                Look(view, now, p, actions, hit: false);
                if (!was && LookBusy)
                    actions.Add(new NoteAction("🚀 Başlangıç: önce karakter penceresine (C) ve envantere (I) bakılıyor" + (LookMapAtStart ? ", sonra M haritasına." : ".")));
                // Not looked at (not calm: a mob being hit, ...): farmed meanwhile, looked at as soon as it can.
                return LookBusy;
            }
        }
        if (_start == StartStep.Map)
        {
            // The engine opens the M map and reads it: the character stands meanwhile.
            Release(actions, p);
            Enter(BotPhase.Searching, now);
            if (now - _startMapSince < StartMapMost)
                return true;
            _start = StartStep.Buff;
            _startBuffSince = now;
        }
        if (_start == StartStep.Buff)
        {
            Release(actions, p);
            var slots = view.Skills;
            bool waiting = ScreenSkillsOn(view, p) && slots != null
                           && Enumerable.Range(0, Math.Min(slots.Count, _kinds.Length))
                               .Any(i => slots[i].Filled && _kinds[i] == SkillKind.Buff && BuffOff(i, slots[i], view));
            if (waiting && now - _startBuffSince < StartBuffMost)
            {
                Enter(BotPhase.Searching, now);
                return true;
            }
            _start = StartStep.Done;
            actions.Add(new NoteAction("🚀 Başlangıç tamam (C, I" + (LookMapAtStart ? ", M" : "") + " pencerelerine bakıldı" + (waiting ? ", buff simgesi görülemedi" : ", buff'lar açık") + "); farma başlanıyor."));
        }
        return false;
    }
}
