using System.Diagnostics;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>What the live map shows beyond the character's surroundings (every mob of the map, the ground, the learned
/// obstacles), and the crowds a long trip goes round.</summary>
internal sealed partial class BotEngine
{
    /// <summary>The whole map's mobs are read again after this long at the earliest, and only while someone looks at the map.</summary>
    private static readonly TimeSpan FarMobsEvery = TimeSpan.FromSeconds(3);
    /// <summary>A trip at least this long (world units, 60 m) goes round the crowds.</summary>
    internal const double CrowdTrip = 6000;

    private sealed record FarLook(string Map, TimeSpan At, TimeSpan Next, List<WorldMob> Mobs);
    private volatile FarLook? _farLook;
    private int _farReading;
    /// <summary>The crowds as they were when this trip began; null: a short trip, or the list can't be read.</summary>
    private volatile CrowdMap? _tripCrowd;

    /// <summary>The map's ground and obstacles as the bot knows them (null: not read yet).</summary>
    public MapTerrain? TerrainOf(string map) => _terrain.Of(map);

    /// <summary>The places of a map the bot ran into something the map's obstacles don't show.</summary>
    public IReadOnlyList<(double X, double Y, double Radius)> LearnedObstacles(string map) => _obstacles.Sized(map, default, 1e9);

    /// <summary>
    /// Every mob and Metin stone of the map, a few seconds old at most; empty until the first reading is done. Read aside, so
    /// the window never waits for it.
    /// </summary>
    public IReadOnlyList<WorldMob> FarMobs(WorldSnapshot world)
    {
        var now = _clock.Elapsed;
        var look = _farLook;
        bool here = look?.Map == world.MapName;
        if ((!here || now >= look!.Next) && Interlocked.CompareExchange(ref _farReading, 1, 0) == 0)
            Background.Run(() =>
            {
                try
                {
                    var took = Stopwatch.StartNew();
                    var mobs = WholeMap(world);
                    // A slow computer is not kept busy by it (the bot's own reading waits meanwhile).
                    var pause = TimeSpan.FromTicks(Math.Max(FarMobsEvery.Ticks, took.Elapsed.Ticks * 40));
                    _farLook = new(world.MapName, now, _clock.Elapsed + pause, mobs);
                }
                finally { Volatile.Write(ref _farReading, 0); }
                return Task.CompletedTask;
            }, "Haritadaki mobların okunması");
        return here ? look!.Mobs : [];
    }

    /// <summary>The crowds for a trip that begins now: taken once, kept until it ends.</summary>
    private CrowdMap? TripCrowd(WorldSnapshot world, Vec3 target) =>
        world.Player.DistanceXY(target) < CrowdTrip ? null
            : new CrowdMap([.. WholeMap(world).Where(m => !m.IsMetin).Select(m => (m.Position.X, m.Position.Y))]);
}
