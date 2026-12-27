using SekoBot.Config;
using SekoBot.Memory;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// The last metre to an item lying against a tree or a rock (videos of 2026-12-26: an event item at the foot of a trunk, the
/// bot pushing against the trunk 0.8–1.4 m off, never pressing the key, then giving up; ~30 times that night). The key was
/// only pressed within the distance it surely reaches; and the bot stood where the map's way ended.
/// So once it gets no nearer: the key is tried from where it may still reach, and the item is walked at straight, then
/// along it to one side and the other — the game itself tells where there is room.
/// </summary>
internal sealed partial class Brain
{
    /// <summary>Not getting nearer for this long: the item is walked at straight, whatever the map says.</summary>
    internal const int LastReachMs = 700;
    /// <summary>Getting this much nearer (world units) is getting on.</summary>
    internal const double LastReachStep = 12;
    /// <summary>The ways tried in turn, how long each (ms) and by how many eighths it is turned from straight at the item:
    /// at it, round it on one side and at it again, then on the other side.</summary>
    internal static readonly (int Ms, int Turn)[] LastReachWays = [(700, 0), (1000, 2), (800, 1), (1600, -2), (800, -1)];
    private long _nearId;
    private double _nearBest;
    private TimeSpan _nearAt = Never, _nearSeen = Never;

    /// <summary>How near the item gone for was come to, and when last nearer (its own clock: the one for giving up counts
    /// 1 m off as being there). A fight in between starts it again.</summary>
    private void NoteNearer(TimeSpan now, long id, double away)
    {
        if (id != _nearId || _nearSeen == Never || now - _nearSeen > Ms(1000) || away < _nearBest - LastReachStep)
            (_nearId, _nearBest, _nearAt) = (id, away, now);
        _nearSeen = now;
    }
    /// <summary>Pressed this often from where the key may just reach.</summary>
    internal const int LastReachPressMs = 500;

    /// <summary>Held up right before the item gone for.</summary>
    private bool HeldUpBefore(GameState state, double away) =>
        away <= PickPlan && _nearAt != Never && state.Time - _nearAt >= Ms(LastReachMs);

    /// <summary>The key pressed for an item it may just reach. Nothing unwanted may come in with it, but with an event's
    /// item or a weapon worth its price it may (as beside it).</summary>
    private void PressAtLastReach(GameState state, BotProfile p, List<BotAction> actions, GroundSpot drop, Vec3 me, Vec3 there)
    {
        double away = me.DistanceXY(there);
        bool dear = drop.Special || drop.Valuable;
        if (away <= PickSure || away > PickMost || state.Picks == null || !HeldUpBefore(state, away) || state.Time - _lastDropTap < Ms(LastReachPressMs))
            return;
        bool May(GameState s) => s.Picks is { } items && s.Position is Vec3 at && items.Any(i => i.Id == drop.Id) &&
                                 (dear || NoJunkLeft(items, at, JustPicked(s.Time)));
        if (!May(state))
            return;
        if (LatestState == null)
            LastPickupScene = PickScene(state, drop.Spot);
        actions.Add(new KeyTapAction(p.Keys.Pickup)
        {
            StillWanted = () =>
            {
                if (LatestState?.Invoke() is not { } live)
                    return true;
                if (!May(live))
                    return false;
                LastPickupScene = PickScene(live, live.Drops.FirstOrDefault(d => d.Id == drop.Id) is { Id: not 0 } lying ? lying.Spot : drop.Spot);
                PickPressed?.Invoke(drop.Id);
                NotePick(live);
                return true;
            },
        });
        LastPickupWhy = "eşyaya daha fazla yaklaşılamayınca";
        _lastDropTap = state.Time;
        _dropPresses++;
    }

    /// <summary>Held up before the item by the ground (nobody asleep and no player right here: those are walked round; for an
    /// event's item or a weapon worth its price one asleep doesn't matter — 2026-12-27: one asleep inside the rock it lay
    /// against, the bot stood 1,4 m off until it gave up):
    /// which of the eight directions to push on in; null: walked as usual.</summary>
    private int? PushOn(GameState state, GroundSpot drop)
    {
        if (state.Camera is not CameraView camera || state.Position is not Vec3 me || drop.At is not Vec3 there || !HeldUpBefore(state, me.DistanceXY(there)) ||
            state.Bodies.Any(b => (b.Player || b.Asleep && !(drop.Special || drop.Valuable)) && b.At.DistanceXY(me) <= MobRoom))
            return null;
        var (right, up) = camera.ToScreenDirection(there.X - me.X, there.Y - me.Y);
        return LastReachWay(right, -up, state.Time - _nearAt);
    }

    /// <summary>The direction (0 = right, 2 = down …) to push on in, held up this long (<see cref="LastReachWays"/>).</summary>
    internal static int LastReachWay(double dx, double dy, TimeSpan heldUp)
    {
        double at = (heldUp.TotalMilliseconds - LastReachMs) % LastReachWays.Sum(w => w.Ms);
        int turn = 0;
        foreach (var way in LastReachWays)
        {
            turn = way.Turn;
            if ((at -= way.Ms) < 0)
                break;
        }
        return (((int)Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4)) + turn) % 8 + 8) % 8;
    }
}
