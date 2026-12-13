using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>GÖRÜNTÜ mode: where the character is on the map counted into the heat map (<see cref="VisionHeat"/>).</summary>
internal sealed partial class BotEngine
{
    private TimeSpan? _heatAt;
    private int _heatStucks;
    private TimeSpan _heatSavedAt;

    /// <summary>
    /// Where the character is on the map (world units), when sure: on the way by the open M map's last look (and the
    /// little map's walk since), farming by the farm area's place (agreed with by the M map) and the little map.
    /// </summary>
    private (string Map, double X, double Y)? WorldNow(int height)
    {
        if (!_mapTracker.Known)
            return null;
        double perUnit = Math.Max(0.0001, MinimapTracker.PixelsPerMetre(height) / 100);
        if (_sellTrip != SellTrip.None)
            return _mapLook == MapLook.Open && _bigFix is { } fix
                ? (fix.Map, fix.X + (_mapTracker.X - fix.MapX) / perUnit, fix.Y + (_mapTracker.Y - fix.MapY) / perUnit)
                : null;
        return _areaChecked && _areaSure && FarmPlaceNow() is { } farm
            ? (farm.Map, farm.X + (_mapTracker.X - _areaHome.X) / perUnit, farm.Y + (_mapTracker.Y - _areaHome.Y) / perUnit)
            : null;
    }

    /// <summary>Each little map look: the time since counted where the character is; caught spots counted; written each minute.</summary>
    private void HeatTick(TimeSpan now, int height)
    {
        if (!BotRunning)
        {
            _heatAt = null;
            return;
        }
        double seconds = _heatAt is { } was ? (now - was).TotalSeconds : 0;
        _heatAt = now;
        int stucks = _visionBrain?.Stucks ?? 0;
        bool caught = stucks != _heatStucks;
        _heatStucks = stucks;
        if (WorldNow(height) is { } at)
        {
            VisionHeat.Shared.Add(at.Map, at.X, at.Y, _sellTrip != SellTrip.None, seconds);
            if (caught)
                VisionHeat.Shared.Stuck(at.Map, at.X, at.Y);
        }
        if (now - _heatSavedAt >= TimeSpan.FromMinutes(1))
        {
            _heatSavedAt = now;
            Task.Run(VisionHeat.Shared.Save);
        }
    }
}
