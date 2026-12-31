using SekoBot.Config;
using SekoBot.Memory;

namespace SekoBot.Config
{
/// <summary>The best place found to farm: its middle and what was seen around it.</summary>
internal sealed class FarmSpot
{
    public string MapName { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
    public DateTime FoundAt { get; set; }
    /// <summary>Mobs seen within <see cref="FarmSpotFinder.Radius"/> of it.</summary>
    public int Mobs { get; set; }
    /// <summary>The most common mobs there, e.g. "Siyah Ayı ×5, Kaplan ×3".</summary>
    public string Names { get; set; } = "";

    public Vec3 Position => new(X, Y, Z);
}
}

namespace SekoBot.Bot
{

/// <summary>
/// Picks the best place to farm from the mobs seen (memory shows them up to ~40 m around): every
/// point on a 5 m grid is scored by the experience an hour farming the mobs within 15 m of it
/// would bring, and the best point wins. Pure logic; the walking around to see more is done by
/// the engine.
/// <para>
/// Experience an hour, not the sum of the mobs: five boars (61 EXP each) must not beat a Black
/// Bear (384) just because there are more of them. Every mob takes its kill time + 1 s + the
/// walk to the next one (the fewer mobs, the further apart: the 15 m circle shared out); killing
/// them all takes at least <see cref="RespawnSec"/> — after that one waits for them to come back.
/// So: total EXP ÷ max(time to kill them all, respawn). Preferred Metin stones count ×3.
/// </para>
/// </summary>
internal static class FarmSpotFinder
{
    public const double Radius = 1500;   // mobs within 15 m of a spot count for it
    public const double Grid = 500;      // candidate spots every 5 m
    /// <summary>How long the mobs of a place take to come back when not measured yet (an estimate, seconds).</summary>
    public const double RespawnSec = 60;
    /// <summary>Walking with stops, in world units a second (as in the target choice).</summary>
    private const double WalkSpeed = 200;

    /// <summary>Experience an hour farming around one spot (the mobs within <see cref="Radius"/>).</summary>
    public static double Score(IReadOnlyCollection<WorldMob> mobs, BotProfile profile, Vec3 spot, int attackPower,
        Func<int, double?>? respawn = null, int level = 0, bool fit = false) =>
        PerHourAround(mobs.Where(m => BotEngine.Wanted(m, profile, level, fit) && m.Position.DistanceXY(spot) <= Radius).ToList(),
            profile, attackPower, respawn);

    private static double PerHourAround(List<WorldMob> around, BotProfile profile, int attackPower, Func<int, double?>? respawn)
    {
        if (around.Count == 0)
            return 0;
        double dps = Math.Max(50, attackPower);
        double Exp(WorldMob m)
        {
            double exp = m.Exp > 0 ? m.Exp : m.MaxHp * 0.3;
            return m.IsMetin && profile.Metins == MetinMode.Prefer ? exp * 3 : exp;
        }
        double spacing = Math.Sqrt(Math.PI * Radius * Radius / around.Count); // between two mobs
        double seconds = around.Sum(m => m.MaxHp / dps + 1 + spacing / WalkSpeed);
        var waits = around.Select(m => respawn?.Invoke(m.Level) ?? RespawnSec).OrderBy(w => w).ToList();
        return around.Sum(Exp) / Math.Max(seconds, waits[waits.Count / 2]) * 3600;
    }

    public static FarmSpot? Best(IReadOnlyCollection<WorldMob> mobs, BotProfile profile, Vec3 from, string map,
        int attackPower, double maxDistance = 8000, Func<int, double?>? respawn = null, Func<Vec3, bool>? allowed = null, int level = 0,
        bool fit = false) => Best(mobs, profile, from, map, attackPower, out _, maxDistance, respawn, allowed, level, fit);

    public static FarmSpot? Best(IReadOnlyCollection<WorldMob> mobs, BotProfile profile, Vec3 from, string map,
        int attackPower, out double bestScore, double maxDistance = 8000, Func<int, double?>? respawn = null,
        Func<Vec3, bool>? allowed = null, int level = 0, bool fit = false)
    {
        bestScore = 0;
        var wanted = mobs.Where(m => BotEngine.Wanted(m, profile, level, fit)).ToList();
        if (wanted.Count == 0)
            return null;
        // Experience an hour from a group of mobs farmed together.
        double PerHour(List<WorldMob> around) => PerHourAround(around, profile, attackPower, respawn);
        // By squares as wide as the radius: with the whole map's mobs, only those around a spot are looked at.
        var squares = wanted.ToLookup(m => (X: Math.Floor(m.Position.X / Radius), Y: Math.Floor(m.Position.Y / Radius)));
        List<WorldMob> Around(Vec3 spot)
        {
            var near = new List<WorldMob>();
            double cx = Math.Floor(spot.X / Radius), cy = Math.Floor(spot.Y / Radius);
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
                foreach (var m in squares[(cx + dx, cy + dy)])
                    if (m.Position.DistanceXY(spot) <= Radius)
                        near.Add(m);
            return near;
        }
        double minX = wanted.Min(m => m.Position.X), maxX = wanted.Max(m => m.Position.X);
        double minY = wanted.Min(m => m.Position.Y), maxY = wanted.Max(m => m.Position.Y);
        Vec3? best = null;
        for (double x = Math.Floor(minX / Grid) * Grid; x <= maxX; x += Grid)
        for (double y = Math.Floor(minY / Grid) * Grid; y <= maxY; y += Grid)
        {
            var spot = new Vec3(x, y, from.Z);
            if (spot.DistanceXY(from) > maxDistance || allowed != null && !allowed(spot))
                continue;
            double score = PerHour(Around(spot));
            if (score > bestScore)
            {
                bestScore = score;
                best = spot;
            }
        }
        if (best is not Vec3 b)
            return null;
        var around = Around(b);
        return new FarmSpot
        {
            MapName = map,
            X = b.X,
            Y = b.Y,
            Z = from.Z,
            FoundAt = DateTime.Now,
            Mobs = around.Count,
            Names = string.Join(", ", around.GroupBy(m => m.Name).OrderByDescending(g => g.Count()).Take(3)
                .Select(g => $"{g.Key} ×{g.Count()}")),
        };
    }
}
}
