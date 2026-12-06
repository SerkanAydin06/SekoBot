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
    public bool Looking => _lookSteps.Count > 0 || _lookOpen != null;

    private void ResetLook(TimeSpan now)
    {
        _lookSteps.Clear();
        _lookOpen = null;
        _lookNext = now + LookFirst;
    }

    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(700);

    /// <summary>The steps of a look: the character window, then the inventory's pages, an item pointed at and clicked
    /// (its name shows, its menu opens: pictures kept to learn them; the menu closed with Esc, nothing done with it).</summary>
    private void PlanLook(BotProfile p)
    {
        var k = p.Keys;
        void Step(Func<VisionView, int, int, List<BotAction>> act, TimeSpan wait) => _lookSteps.Enqueue((act, wait));
        Step((_, _, _) => { _lookOpen = k.Character; return [new KeyTapAction(k.Character)]; }, WindowShows);
        Step((_, _, _) => { _lookOpen = null; return [new ShotAction("karakter-penceresi"), new KeyTapAction(k.Character)]; }, WindowGoes);
        // The inventory opened (unless it already is: the key opens and closes it).
        Step((v, _, _) => { _lookOpen = k.Inventory; return v.Inventory ? [] : [new KeyTapAction(k.Inventory)]; }, WindowShows);
        Step((_, _, _) => [new ShotAction("envanter")], TimeSpan.Zero);
        for (int page = 1; page < Vision.ScreenInventory.Pages; page++)
        {
            int pg = page;
            // A page found locked (the 3rd and 4th need an upgrade): not looked at.
            if (PageLocked?.Invoke(pg) == true)
                continue;
            Step((_, w, h) => [new ClickAction(Vision.ScreenInventory.Tab(w, h, pg))], Short);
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
        Calm = !hit && !view.State.HasTarget && !_attackHeld && _pull != PullState.Pulling && _lastItem == null
               && Phase is BotPhase.Searching or BotPhase.Moving or BotPhase.Turning
               && !MobClose(view);
        if (!Looking)
        {
            bool calm = Calm;
            if (!force && (now < _lookNext || !calm))
                return false;
            Release(actions, p);
            PlanLook(p);
            _lookWait = now;
        }
        Release(actions, p);
        // Hit meanwhile: the window closed, looked at again later.
        if (hit && !force)
        {
            if (_lookOpen is Keys open)
            {
                actions.Add(new KeyTapAction(p.Keys.CloseWindow));
                actions.Add(new KeyTapAction(open));
            }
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
            return false;
        }
        var (act, wait) = _lookSteps.Dequeue();
        actions.AddRange(act(view, view.State.Width, view.State.Height));
        _lookWait = now + wait;
        if (_lookSteps.Count == 0 && _lookOpen == null)
            _lookNext = now + LookEvery;
        return true;
    }
}
