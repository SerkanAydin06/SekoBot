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
    private readonly Queue<(Func<BotProfile, int, int, List<BotAction>> Act, TimeSpan Wait)> _lookSteps = new();
    /// <summary>The window open now (closed with this key if the look is broken off).</summary>
    private Keys? _lookOpen;
    private TimeSpan _lookNext, _lookWait;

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
        void Step(Func<BotProfile, int, int, List<BotAction>> act, TimeSpan wait) => _lookSteps.Enqueue((act, wait));
        Step((_, _, _) => { _lookOpen = k.Character; return [new KeyTapAction(k.Character)]; }, WindowShows);
        Step((_, _, _) => { _lookOpen = null; return [new ShotAction("karakter-penceresi"), new KeyTapAction(k.Character)]; }, WindowGoes);
        Step((_, _, _) => { _lookOpen = k.Inventory; return [new KeyTapAction(k.Inventory)]; }, WindowShows);
        Step((_, _, _) => [new ShotAction("envanter")], TimeSpan.Zero);
        for (int page = 1; page < Vision.ScreenInventory.Pages; page++)
        {
            int pg = page;
            Step((_, w, h) => [new ClickAction(Vision.ScreenInventory.Tab(w, h, pg))], Short);
            Step((_, _, _) => [new ShotAction("envanter-" + (pg + 1))], TimeSpan.Zero);
        }
        Step((_, w, h) => [new ClickAction(Vision.ScreenInventory.Tab(w, h, 0))], Short);
        foreach (var (row, column) in new[] { (1, 0), (0, 0), (2, 2) })
        {
            int r = row, c = column;
            Step((_, w, h) => [new HoverAction(Vision.ScreenInventory.Middle(w, h, r, c))], Short);
            Step((_, _, _) => [new ShotAction($"ipucu-{r}-{c}")], TimeSpan.Zero);
        }
        Step((_, w, h) => [new ClickAction(Vision.ScreenInventory.Middle(w, h, 1, 0))], Short);
        Step((_, _, _) => [new ShotAction("esya-menusu"), new KeyTapAction(k.CloseWindow)], Short);
        Step((_, _, _) => [new ShotAction("menu-kapandi")], TimeSpan.Zero);
        Step((_, _, _) => { _lookOpen = null; return [new KeyTapAction(k.Inventory)]; }, WindowGoes);
    }

    /// <summary>A mob's name near the character (it may come at it while a window is open).</summary>
    private static bool MobClose(VisionView view)
    {
        var me = Stands(view.State);
        double most = view.State.Height * 0.25;
        return view.Mobs.Any(m => Math.Abs(m.Body.X - me.X) < most && Math.Abs(m.Body.Y - me.Y) < most);
    }

    private bool Look(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions, bool hit)
    {
        if (!Looking)
        {
            bool calm = !hit && !view.State.HasTarget && !_attackHeld && _pull != PullState.Pulling && _lastItem == null
                        && Phase is BotPhase.Searching or BotPhase.Moving or BotPhase.Turning
                        && !MobClose(view);
            if (now < _lookNext || !calm)
                return false;
            Release(actions, p);
            PlanLook(p);
            _lookWait = now;
        }
        Release(actions, p);
        // Hit meanwhile: the window closed, looked at again later.
        if (hit)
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
        actions.AddRange(act(p, view.State.Width, view.State.Height));
        _lookWait = now + wait;
        if (_lookSteps.Count == 0 && _lookOpen == null)
            _lookNext = now + LookEvery;
        return true;
    }
}
