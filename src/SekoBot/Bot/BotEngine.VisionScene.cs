using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ: the side panel's live map from the screen alone (no memory read). The little map gives where the character
/// moves; the last M map look puts the little map on the map (its roads, mountains and shops); without one, the saved
/// farm area's place does; without that the map is drawn round the farm area's middle, with no ground.
/// </summary>
internal sealed partial class BotEngine
{
    public MapScene? VisionScene()
    {
        if (_visionBrain?.Seen is not { } seen || seen.Me is not { } me || seen.Height <= 0)
            return null;
        var profile = Profile;
        double perUnit = MinimapTracker.PixelsPerMetre(seen.Height) / 100; // little map pixels per world unit
        string map = "";
        Func<double, double, (double X, double Y)> world;
        var farm = FarmPlaceNow();
        if (_bigFix is { } fix)
        {
            map = fix.Map;
            world = (x, y) => (fix.X + (x - fix.MapX) / perUnit, fix.Y + (y - fix.MapY) / perUnit);
        }
        else if (farm != null)
        {
            map = farm.Map;
            world = (x, y) => (farm.X + (x - farm.HomeX) / perUnit, farm.Y + (y - farm.HomeY) / perUnit);
        }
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
        var caught = seen.Caught.Select(c => { var at = world(c.X, c.Y); return (at.X, at.Y, caughtMetres); }).ToList();
        // Which way the camera looks: the screen's up on the little map (by the keys' way learnt).
        double? yaw = seen.Heading is double a ? Math.Atan2(-Math.Cos(a), Math.Sin(a)) * 180 / Math.PI : null;
        string head = map.Length > 0 ? MapNames.Full(map) + "  ·  görüntüden" : "Küçük haritadan  ·  görüntüden";
        string sub = map.Length > 0 ? $"X {here.X / 100:0}   Y {here.Y / 100:0}" : "harita yeri M haritasına bakılınca bulunur";
        if (area is { } a2)
            sub += $"   ·   alanın ortasına {Math.Sqrt(Math.Pow(here.X - a2.X, 2) + Math.Pow(here.Y - a2.Y, 2)) / 100:0} m";
        string counts = $"ekranda {seen.MobsOnScreen} mob  ·  {seen.ItemsOnScreen} eşya" + (seen.MobsOnScreen > mobs.Count ? "  ·  ekran ölçüsü öğrenilince haritada görünür" : "")
                        + (caught.Count > 0 ? $"  ·  {caught.Count} takılma noktası" : "");
        return new MapScene(map, head, sub, here.X, here.Y, yaw, mobs, items, [], way, area, caught, counts, Screen: true);
    }
}
