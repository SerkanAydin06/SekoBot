using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ: the side panel's live map from the screen alone (no memory read). The little map gives where the character
/// moves; the last M map look puts the little map on the map (its roads, mountains and shops); without one, the saved
/// farm area's place does; without that the map is drawn round the farm area's middle, with no ground.
/// </summary>
internal sealed partial class BotEngine
{
    /// <summary>
    /// The little map put on the map (world units): by the last M map look, else by the farm area's kept place. Null:
    /// neither known (the map not known).
    /// </summary>
    private (string Map, Func<double, double, (double X, double Y)> World, Func<double, double, (double X, double Y)> Little)? MapPlacing(int height)
    {
        if (height <= 0)
            return null;
        double perUnit = MinimapTracker.PixelsPerMetre(height) / 100; // little map pixels per world unit
        if (_bigFix is { } fix)
            return (fix.Map, (x, y) => (fix.X + (x - fix.MapX) / perUnit, fix.Y + (y - fix.MapY) / perUnit),
                (x, y) => (fix.MapX + (x - fix.X) * perUnit, fix.MapY + (y - fix.Y) * perUnit));
        if (FarmPlaceNow() is { } farm)
            return (farm.Map, (x, y) => (farm.X + (x - farm.HomeX) / perUnit, farm.Y + (y - farm.HomeY) / perUnit),
                (x, y) => (farm.HomeX + (x - farm.X) * perUnit, farm.HomeY + (y - farm.Y) * perUnit));
        return null;
    }

    private string _obstaclesFedMap = "";
    private TimeSpan _obstaclesFedAt;
    private int _obstaclesFedVersion = -1;

    /// <summary>
    /// The sure obstacles kept on this map near the farm area handed to the brain as its bad spots (not walked into from
    /// the first minute; again every few minutes, other PARDUS learn too).
    /// </summary>
    private void FeedObstacles(TimeSpan now, VisionBrain brain)
    {
        if (brain.Seen is not { Home: { } home } seen || MapPlacing(seen.Height) is not { } placing)
            return;
        // Again at once when the user changed them on the live map.
        if (placing.Map == _obstaclesFedMap && now - _obstaclesFedAt < TimeSpan.FromMinutes(5) && VisionObstacles.Version == _obstaclesFedVersion)
            return;
        (_obstaclesFedMap, _obstaclesFedAt, _obstaclesFedVersion) = (placing.Map, now, VisionObstacles.Version);
        double near = MinimapTracker.PixelsPerMetre(seen.Height) * 150; // 150 m round the area's middle
        // A line or a box is many spots over its whole shape (about one reach apart: no gap to slip through).
        double step = VisionBrain.BadReach / (MinimapTracker.PixelsPerMetre(seen.Height) / 100);
        var spots = VisionObstacles.On(placing.Map).Where(s => s.Sure)
            .SelectMany(s => s.Fill(step))
            .Select(s => placing.Little(s.X, s.Y))
            .Where(p => Math.Abs(p.X - home.X) < near && Math.Abs(p.Y - home.Y) < near)
            .Select(p => new System.Drawing.Point((int)Math.Round(p.X), (int)Math.Round(p.Y)))
            .ToList();
        brain.UseBadSpots(spots);
    }

    public MapScene? VisionScene()
    {
        if (_visionBrain?.Seen is not { } seen || seen.Me is not { } me || seen.Height <= 0)
            return null;
        var profile = Profile;
        double perUnit = MinimapTracker.PixelsPerMetre(seen.Height) / 100; // little map pixels per world unit
        string map = "";
        Func<double, double, (double X, double Y)> world;
        var farm = FarmPlaceNow();
        if (MapPlacing(seen.Height) is { } placing)
            (map, world) = (placing.Map, placing.World);
        else
        {
            var o = seen.Home ?? me;
            world = (x, y) => ((x - o.X) / perUnit, (y - o.Y) / perUnit);
        }
        var here = world(me.X, me.Y);
        // The farm area: its place on the map when known, else its middle on the little map.
        (double X, double Y, double Metres)? area = profile.LeashMeters <= 0 ? null
            : farm != null && farm.Map == map ? (farm.X, farm.Y, profile.LeashMeters)
            : seen.Home is { } home ? (world(home.X, home.Y).X, world(home.X, home.Y).Y, profile.LeashMeters)
            : null;
        // The way walked: the trip's (to the seller / back), else straight back to the area's middle when out of it.
        IReadOnlyList<(double X, double Y)>? way = seen.Trip is { Count: > 0 } trip ? [.. trip.Select(t => world(t.X, t.Y))]
            : seen.Returning && area is { } back ? [(back.X, back.Y)] : null;
        var mobs = seen.Mobs.Select(m => { var at = world(m.X, m.Y); return new MapScene.Mob(at.X, at.Y, Target: m.Target); }).ToList();
        var items = seen.Items.Select(i => world(i.X, i.Y)).ToList();
        double caughtMetres = VisionBrain.BadReach / perUnit / 100;
        // The obstacles the user put on this map (the brain's are the same ones, on the little map).
        var caught = map.Length > 0
            ? VisionObstacles.On(map).Where(s => s.Sure).Select(s => (s.X, s.Y, s.Size / 100)).ToList()
            : seen.Caught.Select(c => { var at = world(c.X, c.Y); return (at.X, at.Y, caughtMetres); }).ToList();
        // Which way the character faces (walks / last walked).
        double? yaw = seen.Facing is double a ? a * 180 / Math.PI : null;
        string head = map.Length > 0 ? MapNames.Full(map) + "  ·  görüntüden" : "Küçük haritadan  ·  görüntüden";
        string sub = map.Length > 0 ? $"X {here.X / 100:0}   Y {here.Y / 100:0}" : "harita yeri M haritasına bakılınca bulunur";
        if (area is { } a2)
            sub += $"   ·   alanın ortasına {Math.Sqrt(Math.Pow(here.X - a2.X, 2) + Math.Pow(here.Y - a2.Y, 2)) / 100:0} m";
        string counts = $"ekranda {seen.MobsOnScreen} mob  ·  {seen.ItemsOnScreen} eşya" + (seen.MobsOnScreen > mobs.Count ? "  ·  ekran ölçüsü öğrenilince haritada görünür" : "")
                        + (caught.Count > 0 ? $"  ·  {caught.Count} engel" : "");
        var shapes = map.Length > 0 ? VisionObstacles.On(map).Where(s => s.Sure).ToList() : null;
        var planned = way == null && PlannedWay() is { } plan && plan.Map == map ? (plan.From, (IReadOnlyList<(double X, double Y)>)plan.Corners, plan.Source) : default((
            (double X, double Y) From, IReadOnlyList<(double X, double Y)> Corners, string Source)?);
        return new MapScene(map, head, sub, here.X, here.Y, yaw, mobs, items, [], way, area, caught, counts, Screen: true) { Shapes = shapes, Planned = planned };
    }
}
