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
    private bool _walking;

    /// <param name="walking">Pressed walking on, not standing by the item (told: whether the game takes it that way too).</param>
    public void Pressed(WorldSnapshot? world, long wanted, TimeSpan now, bool walking = false)
    {
        lock (_gate)
        {
            if (_before != null && now - _at <= Watch)
            {
                _presses++;
                return;
            }
            (_before, _wanted, _at, _presses, _walking) = (world, wanted, now, 1, walking);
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
                return $"{(d.Id == _wanted ? "*" : "")}{d.Vnum}:{Math.Sqrt(dx * dx + dy * dy):0}/{turn}/{d.Order}{Mark(d.Whose)}{(gone.Any(g => g.Id == d.Id) ? "+" : "")}";
            }
            return $"🔬 Z {_presses}× {(now - _at).TotalMilliseconds:0} ms{(_walking ? " yürürken" : "")}: {string.Join(" ", round.Take(8).Select(One))}";
        }
    }

    /// <summary>Whose: b ours, f ours and free by now, s free, ? no owner written, x someone's.</summary>
    private static string Mark(DropOwnership whose) =>
        whose switch { DropOwnership.Ours => "b", DropOwnership.OursFree => "f", DropOwnership.Free => "s", DropOwnership.NoOwner => "?", DropOwnership.Others => "x", _ => "" };

    /// <summary>Whose an item is, in words.</summary>
    internal static string Words(GroundItem d) => d.Whose switch
    {
        DropOwnership.Ours => d.Owner.Length > 0 ? $"bizim, üstünde {d.Owner} yazıyor" : "bizim", DropOwnership.OursFree => "bizimdi, herkese açılmıştı", DropOwnership.Free => "serbestti",
        DropOwnership.NoOwner => "sahibi yazmıyordu", DropOwnership.Others => d.Owner.Length > 0 ? $"başkasının: {d.Owner}" : "başkasınındı", _ => "sahibi okunamadı",
    };

    /// <summary>The items the key could have meant when the game said one isn't ours, with whose each is in memory.</summary>
    internal static string? Refused(WorldSnapshot world)
    {
        var near = (world.Drops ?? []).Select(d => (Item: d, Away: d.Position.DistanceXY(world.Player))).Where(d => d.Away <= 150).OrderBy(d => d.Away).Take(6).ToList();
        return near.Count == 0 ? null : "🔬 \"Toplayamazsın\" — yanımızdakiler: "
            + string.Join(", ", near.Select(d => $"{ItemBook.NameOf(d.Item.Vnum)} ({d.Away:0}/{d.Item.Order}, {Words(d.Item)})")) + ".";
    }

    /// <summary>
    /// The game refused an item while one beside us read "ours" with someone else's name over it (2026-12-20 after an
    /// update: "hhhhuu" written, the "ours" byte set, our own name not seen on an item yet): the name is the truth.
    /// </summary>
    internal static bool OthersNamed(WorldSnapshot world, string me) => me.Length > 0 && (world.Drops ?? []).Any(d =>
        d.Whose == DropOwnership.Ours && d.Owner is { Length: > 0 } o && o != "null" && o != me && d.Position.DistanceXY(world.Player) <= 150);

    internal static double Turn(double degrees) => degrees - 360 * Math.Floor((degrees + 180) / 360);
}
