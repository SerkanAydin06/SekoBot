using SekoBot.Config;

namespace SekoBot.Bot;

internal sealed partial class VisionBrain
{
    /// <summary>Mobs this near (of the screen's height) are walked away from while the HP fills after dying.</summary>
    internal const double FleeFrom = 0.4;
    /// <summary>Walked away at most this long (then the HP filled where it stands; back to the area after).</summary>
    internal static readonly TimeSpan FleeMost = TimeSpan.FromSeconds(25);
    private bool _fleeing;
    private TimeSpan _fleeTurnAt = TimeSpan.FromDays(-1);
    private int _fleeTurn;

    /// <summary>
    /// Back up at the farm, the HP filling: walked away from the mobs near (the way most of them aren't), the potions
    /// going on (the user: "farm alanında ölünce de … uzaklaşsın canını doldurarak hemen"); none near: it stands. Back
    /// to the area and farming on once the HP is full (the area's limit walks it back).
    /// </summary>
    private void Flee(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions)
    {
        int h = view.State.Height;
        var me = Stands(view.State);
        double fx = 0, fy = 0;
        foreach (var mob in view.Mobs)
        {
            double mx = mob.Body.X - me.X, my = mob.Body.Y - me.Y, d = Math.Sqrt(mx * mx + my * my);
            if (d < 1 || d > h * FleeFrom)
                continue;
            // The nearer, the more it counts.
            fx -= mx / d * (h * FleeFrom / d);
            fy -= my / d * (h * FleeFrom / d);
        }
        double len = Math.Sqrt(fx * fx + fy * fy);
        if (len < 0.5 || now - _recoverSince > FleeMost)
        {
            SetMoves([], actions);
            _fleeing = false;
            return;
        }
        if (!_fleeing)
        {
            _fleeing = true;
            _fleeTurn = 0;
            _stillSince = null;
            actions.Add(new NoteAction("💀 Can dolarken moblardan uzaklaşılıyor (canı dolunca farm alanına dönülecek)."));
        }
        // Caught on something (the ground not sliding): turned aside a quarter, the other way next time.
        if (view.Slide == 0)
            _stillSince ??= now;
        else if (view.Slide > 0)
            _stillSince = null;
        if (_stillSince is { } still && now - still >= TimeSpan.FromSeconds(1.5) && now - _fleeTurnAt > TimeSpan.FromSeconds(2))
        {
            _fleeTurn = _fleeTurn >= 0 ? -1 : 1;
            _fleeTurnAt = now;
            _stillSince = null;
        }
        if (now - _fleeTurnAt < TimeSpan.FromSeconds(2) && _fleeTurn != 0)
            (fx, fy) = (-fy * _fleeTurn, fx * _fleeTurn);
        var (wx, wy) = AroundMobs(fx, fy, view, null, actions);
        SetMoves(Towards(wx, wy, Math.Sqrt(wx * wx + wy * wy) * 0.38, p), actions);
    }
}
