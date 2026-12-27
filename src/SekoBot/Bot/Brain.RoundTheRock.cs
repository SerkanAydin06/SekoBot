using SekoBot.Memory;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// An important item (an event's, a weapon worth its price) on the far side of a rock or a trunk: gone round it. The last
/// metre's ways (<see cref="LastReachWays"/>) only feel along the near side; come from the other side, more than one in three
/// that could be taken were left (2026-12-27, tried with the real map and a rock 4 m across that kept five weapons in one night).
/// Walked round the item at the distance it is stuck at, an eighth and a half of the circle at a time, then straight at it
/// again. All the way round and never near enough for the key: it lies inside the rock, and is left for good at once.
/// </summary>
internal sealed partial class Brain
{
    /// <summary>Held up this far off at most (world units): further it is a wall, for the map's way round.</summary>
    internal const double RoundMost = 500;
    /// <summary>So much of the circle (degrees) before it is walked at again; so much is all the way round.</summary>
    internal const double RoundLeg = 60, RoundWhole = 330;
    /// <summary>Not nearer for this long walking at it: on round. Not on round for this long: the other way round.</summary>
    internal const int RoundInMs = 500, RoundHeldMs = 900;
    /// <summary>Going round one item this long at most (the whole circle round a rock 4 m across takes about 14 s).</summary>
    internal const int RoundMostMs = 22_000;

    private sealed class Rounding
    {
        public long Id;
        /// <summary>1 or -1: which way round.</summary>
        public int Side = 1;
        public bool Turned, WalkingIn;
        /// <summary>Degrees gone round, in all and since the item was last walked at; the angle seen from the item.</summary>
        public double Swept, Leg, Angle, Nearest = double.MaxValue, Best;
        public TimeSpan Spent, Seen, HeldSince;
        public double HeldLeg;
    }
    private Rounding? _round;
    /// <summary>Items gone all the way round without getting near enough: inside a rock.</summary>
    private readonly HashSet<long> _insideRock = [];
    /// <summary>Items gone round as long as allowed for nothing (a wall): not again.</summary>
    private readonly HashSet<long> _roundedOnce = [];

    /// <summary>Going round what holds us up before an important item: the direction to walk in (0 = right, 2 = down …);
    /// null: not held up, walked as usual.</summary>
    private int? RoundTheRock(GameState state, GroundSpot drop)
    {
        if (!drop.Special && !drop.Valuable || drop.Far || state.Camera is not CameraView camera || state.Position is not Vec3 me || drop.At is not Vec3 there)
            return null;
        // Those hitting us are what holds us up, not the rock: cut down first, as before.
        if (state.Targets.Any(t => t.AttacksMe && t.Distance <= MobsInTheWay))
            return null;
        var now = state.Time;
        double away = me.DistanceXY(there), angle = Math.Atan2(me.Y - there.Y, me.X - there.X) * 180 / Math.PI;
        if (_round is { } old && (old.Id != drop.Id || now - old.Seen > Ms(1500)))
            _round = null;
        if (_round == null)
        {
            if (_roundedOnce.Contains(drop.Id) || away <= PickMost || away > RoundMost || _nearAt == Never || now - _nearAt < Ms(LastReachMs) ||
                state.Bodies.Any(b => b.Player && b.At.DistanceXY(me) <= MobRoom))
                return null;
            _round = new Rounding { Id = drop.Id, Angle = angle, Nearest = away, Seen = now, HeldSince = now };
        }
        var r = _round;
        r.Spent += now - r.Seen;
        r.Seen = now;
        double turned = Math.IEEERemainder(angle - r.Angle, 360) * r.Side;
        r.Angle = angle;
        r.Swept += turned;
        r.Leg += turned;
        r.Nearest = Math.Min(r.Nearest, away);
        if (r.Spent > Ms(RoundMostMs))
        {
            if (_roundedOnce.Count > 200)
                _roundedOnce.Clear();
            _roundedOnce.Add(drop.Id);
            _round = null;
            return null;
        }
        if (r.Swept >= RoundWhole && r.Nearest > PickMost)
        {
            _insideRock.Add(drop.Id);
            return null;
        }
        if (r.WalkingIn)
        {
            if (away < r.Best - LastReachStep)
                (r.Best, r.HeldSince) = (away, now);
            else if (now - r.HeldSince >= Ms(RoundInMs))
                (r.WalkingIn, r.Leg, r.HeldLeg, r.HeldSince) = (false, 0, 0, now);
        }
        else if (r.Leg >= RoundLeg)
            (r.WalkingIn, r.Best, r.HeldSince) = (true, away, now);
        else if (r.Leg > r.HeldLeg + 4)
            (r.HeldLeg, r.HeldSince) = (r.Leg, now);
        else if (now - r.HeldSince >= Ms(RoundHeldMs) && !r.Turned)
        {
            // No way on this side: back round the other way, the circle counted anew.
            (r.Turned, r.Side, r.Swept, r.Leg, r.HeldLeg, r.HeldSince) = (true, -r.Side, 0, 0, 0, now);
        }
        // Straight at it, or across; held up going across, a little away from it.
        double way = angle + 180;
        if (!r.WalkingIn)
            way = angle + r.Side * (now - r.HeldSince >= Ms(RoundHeldMs / 2) ? 50 : 90);
        var (right, up) = camera.ToScreenDirection(Math.Cos(way * Math.PI / 180), Math.Sin(way * Math.PI / 180));
        return ((int)Math.Round(Math.Atan2(-up, right) / (Math.PI / 4)) % 8 + 8) % 8;
    }
}
