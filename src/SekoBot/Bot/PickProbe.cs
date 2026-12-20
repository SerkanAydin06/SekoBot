using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// What each press of the pickup key really took: the items round the character as the key went out (distance, direction
/// from where it faces, place in the game's list) and which of them was gone a moment later. To learn which item the game
/// takes when several lie close (2026-12-20: junk at 38 px came in before the yang at 27 px). Only written to the log.
/// </summary>
internal sealed class PickProbe
{
    /// <summary>Items this near count (world units, 2,5 m); looked at for this long after the press.</summary>
    internal const double Near = 250;
    internal static readonly TimeSpan Watch = TimeSpan.FromMilliseconds(1200);

    private readonly object _gate = new();
    private WorldSnapshot? _before;
    private long _wanted;
    private TimeSpan _at;
    private int _presses;

    public void Pressed(WorldSnapshot? world, long wanted, TimeSpan now)
    {
        lock (_gate)
        {
            if (_before != null && now - _at <= Watch)
            {
                _presses++;
                return;
            }
            (_before, _wanted, _at, _presses) = (world, wanted, now, 1);
        }
    }

    /// <summary>The line for the log once it is known what was taken (null: nothing to tell yet).</summary>
    public string? Tick(WorldSnapshot world, TimeSpan now)
    {
        lock (_gate)
        {
            if (_before is not { } before)
                return null;
            var there = (world.Drops ?? []).Select(d => d.Id).ToHashSet();
            var round = (before.Drops ?? []).Where(d => d.Position.DistanceXY(before.Player) <= Near).OrderBy(d => d.Position.DistanceXY(before.Player)).ToList();
            var gone = round.Where(d => !there.Contains(d.Id)).ToList();
            if (gone.Count == 0 && now - _at <= Watch)
                return null;
            _before = null;
            if (round.Count == 0 || round.Count == 1 && gone.Count == 1)
                return null; // nothing to choose from
            string One(GroundItem d)
            {
                double dx = d.Position.X - before.Player.X, dy = d.Position.Y - before.Player.Y;
                string turn = before.Facing is double f ? $"{Turn(Math.Atan2(dy, dx) * 180 / Math.PI - f):0}°" : "?";
                return $"{(d.Id == _wanted ? "*" : "")}{d.Vnum}:{Math.Sqrt(dx * dx + dy * dy):0}/{turn}/{d.Order}{(d.Takeable == false ? "x" : "")}{(gone.Any(g => g.Id == d.Id) ? "+" : "")}";
            }
            return $"🔬 Z {_presses}× {(now - _at).TotalMilliseconds:0} ms: {string.Join(" ", round.Take(8).Select(One))}";
        }
    }

    internal static double Turn(double degrees) => degrees - 360 * Math.Floor((degrees + 180) / 360);
}
