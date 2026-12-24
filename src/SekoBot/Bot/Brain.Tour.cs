using SekoBot.Memory;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// Several items on the ground are picked up on the shortest round, ending towards the next mobs. (Always going to the nearest
/// one led to and fro: past one item to another and back for the first.)
/// </summary>
internal sealed partial class Brain
{
    /// <summary>At most this many of the nearest items are put in order at once.</summary>
    internal const int TourMost = 6;
    /// <summary>Setting out against the direction walked now costs this much way (world units), right angles half of it.</summary>
    internal const double TourTurn = 130;
    /// <summary>How much of the way from the last item on to the next mob counts.</summary>
    internal const double TourOn = 0.4;

    internal const int HeadingKeptMs = 2500;

    /// <summary>The item to start the round with: its place in <paramref name="items"/>.</summary>
    /// <param name="heading">The direction walked now in the world (any length), or null standing.</param>
    /// <param name="next">Where it goes on afterwards, when known.</param>
    internal static int TourStart(Vec3 me, IReadOnlyList<Vec3> items, (double X, double Y)? heading = null, Vec3? next = null)
    {
        int count = Math.Min(items.Count, TourMost), best = 0;
        if (count < 2 && heading == null)
            return 0;
        double bestWay = double.MaxValue;
        var used = new bool[count];
        void Go(Vec3 at, int first, int done, double way)
        {
            if (way >= bestWay)
                return;
            if (done == count)
            {
                if (next is Vec3 on)
                    way += at.DistanceXY(on) * TourOn;
                if (way < bestWay)
                    (bestWay, best) = (way, first);
                return;
            }
            for (int i = 0; i < count; i++)
            {
                if (used[i])
                    continue;
                used[i] = true;
                double leg = at.DistanceXY(items[i]);
                if (done == 0 && heading is var (hx, hy) && leg > 1 && Math.Sqrt(hx * hx + hy * hy) is > 0.001 and var length)
                    leg += TourTurn * (1 - ((items[i].X - at.X) * hx + (items[i].Y - at.Y) * hy) / (leg * length)) / 2;
                Go(items[i], done == 0 ? i : first, done + 1, way + leg);
                used[i] = false;
            }
        }
        Go(me, 0, 0, 0);
        return best;
    }

    /// <summary>How far a place lies back from the way walked now: 0 straight on (or standing), 1 straight back.</summary>
    private double Back(GameState state, Vec3? to)
    {
        if (state.Position is not Vec3 me || to is not Vec3 at || Heading(state, _profile()) is not var (x, y))
            return 0;
        double length = Math.Sqrt(x * x + y * y) * me.DistanceXY(at);
        return length < 0.001 ? 0 : (1 - ((at.X - me.X) * x + (at.Y - me.Y) * y) / length) / 2;
    }

    /// <summary>The way walked now (or a moment ago, before standing still to hit or pick up), in the world; null when not known.</summary>
    private (double X, double Y)? Heading(GameState state, Config.BotProfile p)
    {
        int way = HeldWay(p);
        if (way < 0 && _meterWalkedAt != Never && state.Time - _meterWalkedAt < Ms(HeadingKeptMs))
            way = _meterWay;
        if (way < 0 || state.Camera is not CameraView camera)
            return null;
        var (right, down) = Steering.Unit(way);
        double yaw = camera.Yaw * Math.PI / 180;
        // (As the way for Steering is turned into a place on the map, see Around.)
        return (-right * Math.Sin(yaw) - down * Math.Cos(yaw), right * Math.Cos(yaw) - down * Math.Sin(yaw));
    }
}
