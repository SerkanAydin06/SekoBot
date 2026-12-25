using SekoBot.Input;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// BELLEK mode: a trip to the market NPC and back walks the routes the user taught (<see cref="VisionRoutes"/>; the user,
/// 2026-12-16), picks up important items lying by the way and drinks potions meanwhile.
/// </summary>
internal sealed partial class BotEngine
{
    /// <summary>BELLEK mode walks the roads it reads, not the taught routes (the user, 2026-12-21: "öğrettiğim rotayı görüntü
    /// modunda kullansak sadece"); the routes stay for GÖRÜNTÜ.</summary>
    internal static readonly bool TaughtInMemory = false;

    /// <summary>Nearer than this to where we go (world units, 25 m) no route is taken: straight there.</summary>
    internal const double TaughtFrom = 2500;
    /// <summary>A route is joined (or left) over more than this (world units, 15 m): the way onto it is looked for.</summary>
    private const double TaughtJoin = 1500;

    /// <summary>
    /// The way from <paramref name="me"/> to <paramref name="target"/> along a taught route, the stretches onto it and from it
    /// found round the map's obstacles; left only for mobs and where this trip got stuck (<paramref name="avoid"/>).
    /// A route covering less than half the straight way isn't begun (<paramref name="on"/>: already walking one, kept).
    /// Null: no route fits.
    /// </summary>
    internal static (List<Vec3> Way, string Name)? TaughtWay(MapTerrain map, IReadOnlyList<VisionRoutes.Route> routes, Vec3 me, Vec3 target,
        IReadOnlyList<MapTerrain.Circle> avoid, bool on)
    {
        double straight = me.DistanceXY(target);
        if (routes.Count == 0 || straight < TaughtFrom
            || VisionRoutes.WayAlong(routes, (me.X, me.Y), (target.X, target.Y), VisionRoutes.JoinReach) is not { } along)
            return null;
        Vec3 At((double X, double Y) p) => new(p.X, p.Y, map.Slopes?.Ground(p.X, p.Y) + MapTerrain.FeetBelow ?? me.Z);
        var line = along.Corners.Select(At).ToList();
        line.RemoveAt(line.Count - 1); // where we go itself: added below
        if (line.Count == 0)
            return null;
        double covered = 0;
        for (int i = 1; i < line.Count; i++)
            covered += line[i].DistanceXY(line[i - 1]);
        // The route passing right by where we go: its last stretch counts too.
        bool endsThere = VisionRoutes.DistanceTo([.. routes.First(r => r.Name == along.Name).Line], target.X, target.Y) <= 50;
        if (endsThere)
            covered += line[^1].DistanceXY(target);
        if (!on && covered < straight / 2)
            return null;
        var way = new List<Vec3>();
        if (me.DistanceXY(line[0]) > TaughtJoin)
        {
            if (map.WayTo(me, line[0], roads: true) is not { Count: > 0 } onto)
                return null;
            way.AddRange(onto.Take(onto.Count - 1));
        }
        way.AddRange(line);
        if (!endsThere && line[^1].DistanceXY(target) > TaughtJoin && map.WayTo(line[^1], target, roads: true) is { Count: > 0 } off)
            way.AddRange(off.Take(off.Count - 1));
        way.Add(target);
        return (avoid.Count > 0 ? map.AroundMobs(me, way, avoid, null) : way, along.Name);
    }

    private string? _taughtTold;
    /// <summary>The walk now goes along a taught route.</summary>
    private bool _onTaught;

    /// <summary>Along a way corner by corner, no shortcut to a further one.</summary>
    private static Vec3 AimAlong(List<Vec3> way, Vec3 me)
    {
        int at = MapTerrain.NextCorner(way, me);
        return me.DistanceXY(way[at]) < 150 && at + 1 < way.Count ? way[at + 1] : way[at];
    }

    // ── Important items lying by the way ──

    private bool _tripLooting;
    /// <summary>A trip is walking (not at the shop): potions are drunk meanwhile.</summary>
    private volatile bool _tripWalking;
    private readonly HashSet<long> _tripDropsTried = [];

    /// <summary>An important item by the way, to be picked up now (null: none).</summary>
    /// <param name="home">On the way back, the bag empty: gear worth its price too, when nothing hinders it.</param>
    private GroundItem? TripDrop(WorldSnapshot world, bool home)
    {
        var profile = Profile;
        if (_tripLooting || !profile.PickUpDrops)
            return null;
        var near = (world.Drops ?? []).Where(d => (PreciousDrops.Important(d, profile) || home && PreciousDrops.Valuable(d, profile) && FreeWay(world, d)) && d.Takeable != false
                && world.Progress?.Fits(d.Vnum) != false && !_tripDropsTried.Contains(d.Id)
                && d.Position.DistanceXY(world.Player) <= SpecialDropRange)
            .OrderBy(d => d.Position.DistanceXY(world.Player)).ToList();
        return near.Count > 0 ? near[0] : null;
    }

    /// <summary>Nobody after us and no mob by the item: a sword isn't worth waking a group on the way.</summary>
    internal static bool FreeWay(WorldSnapshot world, GroundItem item) =>
        !world.Mobs.Any(m => m.Hp > 0 && (m.AttacksMe || m.Position.DistanceXY(item.Position) < TripMobBy));
    internal const double TripMobBy = 500;

    /// <summary>The pick-up key reaches ~80-90 units: stood this near, the second time nearer (it stopped at up to 100, and
    /// three of nine items by the way weren't got: 2026-12-25 02:47, two books at the feet, 10 presses).</summary>
    internal static double TripStand(int round) => round == 0 ? 60 : 35;

    private async Task TakeOnTripAsync(InputExecutor input, GroundItem drop, CancellationToken token)
    {
        _tripDropsTried.Add(drop.Id);
        _tripLooting = true;
        try
        {
            _log($"{(PreciousDrops.Important(drop, Profile) ? "⭐ Yolda önemli eşya" : "💎 Yolda değerli eşya")} ({ItemBook.NameOf(drop.Vnum)}); alınıp yola devam edilecek.");
            bool Lies() => World?.Drops?.Any(d => d.Id == drop.Id) == true;
            for (int round = 0; round < 3 && (round == 0 || Lies()); round++)
            {
                await WalkRouteAsync(input, drop.Position, TimeSpan.FromSeconds(round == 0 ? 15 : 3), token, near: TripStand(round));
                var since = _clock.Elapsed;
                while (Lies() && _clock.Elapsed - since < TimeSpan.FromSeconds(round == 0 ? 2 : 1.6))
                {
                    _pickProbe.Pressed(World, drop.Id, _clock.Elapsed);
                    input.Enqueue(new KeyTapAction(Profile.Keys.Pickup));
                    await Task.Delay(400, token);
                }
            }
            if (Lies())
                _log($"Yoldaki eşya alınamadı ({(World is { } w ? w.Player.DistanceXY(drop.Position) / 100 : 0):0.0} m); yola devam.");
        }
        finally { _tripLooting = false; }
    }
}
