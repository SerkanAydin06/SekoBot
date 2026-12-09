namespace SekoBot.Bot;

internal sealed partial class VisionBrain
{
    /// <summary>How far ahead a mob in the way is looked for, and how near the line walked (of the screen's height).</summary>
    internal const double DodgeAhead = 0.12, DodgeWide = 0.05;
    /// <summary>The side chosen kept this long (no turning left-right-left past the same mob).</summary>
    internal static readonly TimeSpan DodgeKeep = TimeSpan.FromMilliseconds(900);
    private int _dodgeSide;
    private TimeSpan _dodgeUntil = TimeSpan.FromDays(-1);

    /// <summary>
    /// A way on the screen (from the character) turned aside past a mob standing in it, on the side away from the mob
    /// (the user: "önünde mob doğuyor farketmiyor yürümeye çalışıyor hala eşyaya … yanından dolanması lazım"); the
    /// way as it was when nothing stands in it. <paramref name="goal"/>: the mob or item walked to, never gone around.
    /// </summary>
    internal (double X, double Y) AroundMobs(double x, double y, VisionView view, Point? goal, List<BotAction> actions)
    {
        double length = Math.Sqrt(x * x + y * y);
        int h = view.State.Height;
        if (length < 1 || h <= 0 || view.Mobs.Count == 0)
            return (x, y);
        var me = Stands(view.State);
        double ux = x / length, uy = y / length;
        // Not past the goal (a mob by the item or the one walked to is no one in the way).
        double ahead = goal is Point g ? Math.Min(h * DodgeAhead, Distance(g, me) - h * 0.03) : h * DodgeAhead;
        double nearest = double.MaxValue, across = 0;
        foreach (var mob in view.Mobs)
        {
            if (goal is Point gp && Distance(mob.Body, gp) <= h * 0.03)
                continue;
            double mx = mob.Body.X - me.X, my = mob.Body.Y - me.Y;
            double along = mx * ux + my * uy, side = -mx * uy + my * ux;
            if (along <= h * 0.005 || along > ahead || Math.Abs(side) > h * DodgeWide)
                continue;
            if (along < nearest)
                (nearest, across) = (along, side);
        }
        if (nearest == double.MaxValue)
            return (x, y);
        // The mob on one side of the line: passed on the other (the same side kept a moment).
        int pass = _now < _dodgeUntil && _dodgeSide != 0 ? _dodgeSide : across > 0 ? -1 : 1;
        if (_now >= _dodgeUntil)
            actions.Add(new NoteAction("👁 Önünde mob var; yanından dolanılıyor."));
        _dodgeSide = pass;
        _dodgeUntil = _now + DodgeKeep;
        double px = -uy * pass, py = ux * pass;
        return ((ux + px) * length, (uy + py) * length);
    }
}
