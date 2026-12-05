using SekoBot.Config;

namespace SekoBot.Bot;

/// <summary>
/// A mob too strong for the character (fought a while: its HP hardly went down, ours a lot): it is left, the character
/// walks away from it (the HP potions go on), and it isn't gone for again for a while.
/// </summary>
internal sealed partial class VisionBrain
{
    /// <summary>The HP at the start of this target's fight (its highest since) and the target's then.</summary>
    private double _fightHp = 1, _fightTarget = 1;
    /// <summary>Walking away till then (longer while still hit), from where (on screen) at first.</summary>
    private TimeSpan _fleeUntil = TimeSpan.FromDays(-1), _fleeSince;
    private (double X, double Y) _fleeWay;

    /// <summary>Our HP down this much (of full) while the target's went down less than this: too strong.</summary>
    internal const double StrongHpLoss = 0.35, StrongTargetLoss = 0.15;
    /// <summary>Walked away this long (more while still hit, at most <see cref="FleeMost"/>).</summary>
    internal static readonly TimeSpan FleeTime = TimeSpan.FromSeconds(6), FleeMost = TimeSpan.FromSeconds(20);
    /// <summary>A mob too strong isn't gone for again for this long.</summary>
    internal static readonly TimeSpan StrongAvoid = TimeSpan.FromMinutes(3);
    internal bool Fled => _fleeUntil > _now;

    private void Flee(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions, string note)
    {
        Release(actions, p);
        int h = view.State.Height;
        var me = Feet(view.State);
        // The mobs round the character (the strong one among them): not gone for a while; walked away from.
        var near = view.Mobs.Select(m => m.Body).Where(b => Distance(b, me) <= h * 0.25).ToList();
        if (Nearest(view.Mobs.Select(m => m.Body), view.State) is Point strong && !near.Contains(strong))
            near.Add(strong);
        foreach (var b in near)
            _triedMobs.Add((b, now + StrongAvoid));
        double ax = near.Count > 0 ? me.X - near.Average(b => b.X) : 0, ay = near.Count > 0 ? me.Y - near.Average(b => b.Y) : 1;
        if (Math.Abs(ax) + Math.Abs(ay) < 1)
            (ax, ay) = (0, 1);
        _fleeWay = (ax, ay);
        _abandoned = view.State.TargetHp ?? 0;
        _abandonedAt = now;
        _barSeen = false;
        _goal = null;
        _lastItem = null;
        _pull = PullState.Off;
        _pullWant = Math.Max(2, _pullWant - 1);
        _noPullUntil = now + TimeSpan.FromMinutes(2);
        _fleeSince = now;
        _fleeUntil = now + FleeTime;
        _stillSince = null;
        actions.Add(new NoteAction(note));
        Fleeing(view, now, p, actions, false, 1);
    }

    /// <summary>Walking away from a mob too strong (true: done this tick).</summary>
    private bool Fleeing(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions, bool hit, double hp)
    {
        if (now >= _fleeUntil)
            return false;
        // Still hit (it follows): on a while longer.
        if (hit && now - _fleeSince < FleeMost && _fleeUntil - now < TimeSpan.FromSeconds(2))
            _fleeUntil = now + TimeSpan.FromSeconds(2);
        Enter(BotPhase.Moving, now);
        if (_attackHeld)
        {
            actions.Add(new KeyUpAction(p.Keys.Attack));
            _attackHeld = false;
        }
        int h = view.State.Height;
        SetMoves(Towards(_fleeWay.X, _fleeWay.Y, Math.Sqrt(_fleeWay.X * _fleeWay.X + _fleeWay.Y * _fleeWay.Y) * 0.38, p), actions);
        if (view.Slide == 0)
            _stillSince ??= now;
        else if (view.Slide > 0)
            _stillSince = null;
        if (_stillSince is { } still && now - still >= TimeSpan.FromSeconds(2))
        {
            // Can't go that way: the way turned a quarter.
            _fleeWay = (-_fleeWay.Y, _fleeWay.X);
            _stillSince = null;
        }
        if (now >= _fleeUntil)
            SetMoves([], actions);
        return true;
    }
}
