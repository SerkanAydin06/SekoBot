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

    private enum LookStep { None, Character, CharacterClose, Inventory, InventoryClose }
    private LookStep _look;
    private TimeSpan _lookNext, _lookWait;

    /// <summary>A window of the game opened by the bot itself (not to be closed as an advert).</summary>
    public bool Looking => _look != LookStep.None;

    private void ResetLook(TimeSpan now)
    {
        _look = LookStep.None;
        _lookNext = now + LookFirst;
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
        var keys = p.Keys;
        if (_look == LookStep.None)
        {
            bool calm = !hit && !view.State.HasTarget && !_attackHeld && _pull != PullState.Pulling && _lastItem == null
                        && Phase is BotPhase.Searching or BotPhase.Moving or BotPhase.Turning
                        && !MobClose(view);
            if (now < _lookNext || !calm)
                return false;
            Release(actions, p);
            actions.Add(new KeyTapAction(keys.Character));
            (_look, _lookWait) = (LookStep.Character, now + WindowShows);
            return true;
        }
        Release(actions, p);
        // Hit meanwhile: the window closed, looked at again later.
        if (hit && _look is LookStep.Character or LookStep.Inventory)
        {
            actions.Add(new KeyTapAction(_look == LookStep.Character ? keys.Character : keys.Inventory));
            _look = LookStep.None;
            _lookNext = now + TimeSpan.FromMinutes(1);
            return false;
        }
        if (now < _lookWait)
            return true;
        switch (_look)
        {
            case LookStep.Character:
                actions.Add(new ShotAction("karakter-penceresi"));
                actions.Add(new KeyTapAction(keys.Character));
                (_look, _lookWait) = (LookStep.CharacterClose, now + WindowGoes);
                return true;
            case LookStep.CharacterClose:
                actions.Add(new KeyTapAction(keys.Inventory));
                (_look, _lookWait) = (LookStep.Inventory, now + WindowShows);
                return true;
            case LookStep.Inventory:
                actions.Add(new ShotAction("envanter"));
                actions.Add(new KeyTapAction(keys.Inventory));
                (_look, _lookWait) = (LookStep.InventoryClose, now + WindowGoes);
                return true;
            default:
                _look = LookStep.None;
                _lookNext = now + LookEvery;
                return false;
        }
    }
}
