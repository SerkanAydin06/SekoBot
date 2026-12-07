using System.Drawing;

namespace SekoBot.Bot;

/// <summary>
/// What the brain saw this tick, on the little map (its pixels), for the side panel's live map: where the character
/// is, the mobs and items on screen put on the little map (once the screen's scale and the keys' way are learnt), the
/// farm area's middle, the caught spots and the trip's way. All from the screen; written each tick, read by the UI.
/// </summary>
/// <param name="Facing">Which way the character walks / last walked on the little map (radians, 0 east, π/2 south);
/// null: not known yet.</param>
internal sealed record VisionSeen(Point? Me, IReadOnlyList<(double X, double Y, bool Target)> Mobs, IReadOnlyList<(double X, double Y)> Items,
    int MobsOnScreen, int ItemsOnScreen, double? Facing, Point? Home, IReadOnlyList<Point> Caught, IReadOnlyList<Point>? Trip,
    bool Returning, int Height);

internal sealed partial class VisionBrain
{
    private volatile VisionSeen? _seen;
    /// <summary>The last tick's picture of the surroundings (null: not ticked yet).</summary>
    internal VisionSeen? Seen => _seen;

    private double? _facing;

    /// <summary>
    /// The way the character faces: where the keys held walk it (by the keys' way learnt), else the way it last moved on
    /// the little map. (The camera's up was drawn before: the arrow pointed where the screen's top is, not where the
    /// character went.)
    /// </summary>
    private double? Facing()
    {
        var (kx, ky) = KeyWay(_moves, profile());
        if ((kx != 0 || ky != 0) && HeadingKnown && _heading is double h)
            return _facing = Wrap(Math.Atan2(ky, kx) + h);
        if (_trail.Count >= 2)
        {
            var points = _trail.ToArray();
            var (a, b) = (points[^2], points[^1]);
            if (a != b)
                _facing = Math.Atan2(b.Y - a.Y, b.X - a.X);
        }
        return _facing;
    }

    private void NoteSeen(VisionView view)
    {
        var mobs = new List<(double X, double Y, bool Target)>();
        var items = new List<(double X, double Y)>();
        if (view.Map is { } fix && _mapPerScreen is double && HeadingKnown)
        {
            // The mob walked to (its place on the screen when chosen): the one on screen nearest it.
            int target = -1;
            if (_goal is Point goal && view.Mobs.Count > 0)
            {
                double best = 80 * 80;
                for (int i = 0; i < view.Mobs.Count; i++)
                {
                    double d = Math.Pow(view.Mobs[i].Body.X - goal.X, 2) + Math.Pow(view.Mobs[i].Body.Y - goal.Y, 2);
                    if (d < best)
                        (best, target) = (d, i);
                }
            }
            for (int i = 0; i < view.Mobs.Count; i++)
                if (MobOnMap(view.Mobs[i].Body, view) is { } at)
                    mobs.Add((at.X, at.Y, i == target));
            foreach (var item in view.Items)
                if (MobOnMap(new Point(item.Label.X + item.Label.Width / 2, item.Label.Bottom), view) is { } at)
                    items.Add(at);
        }
        var trip = _trip is { } path ? path.Skip(Math.Max(0, _tripAt)).ToList() : null;
        _seen = new VisionSeen(view.Map is { } here ? new Point(here.X, here.Y) : null, mobs, items, view.Mobs.Count, view.Items.Count,
            Facing(), _home, [.. _badSpots], trip, _returning, view.State.Height);
    }
}
