using System.Text.Json;
using SekoBot.Capture;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: at the start, after the character window (C) and the inventory (I), the M map looked at once (the
/// user: "sonra m ile haritada nerede olduğuna bakacak farm yerini öğrenmek için"): the farm area's middle learnt on
/// the map (world units), kept in a file with the little map's middle it belongs to. The trip to the seller walks
/// back there.
/// </summary>
internal sealed partial class BotEngine
{
    /// <summary>The farm area's middle on the map (world units) and on the little map (the area it belongs to).</summary>
    internal sealed record FarmPlace(string Map, double X, double Y, int HomeX, int HomeY);
    private FarmPlace? _farmPlace;
    private bool _farmPlaceRead;
    /// <summary>The place's file of the area in use (the one chosen when the bot started, or switched to since).</summary>
    private string FarmPlacePath => VisionAreas.PlacePath(_areaName);
    /// <summary>Learnt only this near the farm area's middle (the little map's place is surest there: its marks).</summary>
    private const double FarmPlaceNear = 60;

    /// <summary>The farm area's place last learnt (from its file; also with no game open): the live map shows it on its map.</summary>
    internal static FarmPlace? SavedFarmPlace()
    {
        try
        {
            string path = VisionAreas.PlacePath(VisionAreas.Selected);
            return File.Exists(path) ? JsonSerializer.Deserialize<FarmPlace>(File.ReadAllText(path)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>The farm area's place on the map, when known for the area in use.</summary>
    private FarmPlace? FarmPlaceNow()
    {
        if (!_farmPlaceRead)
        {
            _farmPlaceRead = true;
            try
            {
                if (File.Exists(FarmPlacePath))
                    _farmPlace = JsonSerializer.Deserialize<FarmPlace>(File.ReadAllText(FarmPlacePath));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        }
        return _areaChecked && _farmPlace is { } place && place.HomeX == _areaHome.X && place.HomeY == _areaHome.Y ? place : null;
    }

    /// <summary>The M map read near the farm area: its middle's place on the map learnt (averaged over the looks).</summary>
    private void LearnFarmPlace(BigFix fix, int height)
    {
        if (!_areaChecked || !_mapTracker.Known)
            return;
        double perMetre = MinimapTracker.PixelsPerMetre(height), perUnit = perMetre / 100;
        if (Math.Sqrt(Math.Pow(fix.MapX - _areaHome.X, 2) + Math.Pow(fix.MapY - _areaHome.Y, 2)) / perMetre > FarmPlaceNear)
            return;
        double x = fix.X + (_areaHome.X - fix.MapX) / perUnit, y = fix.Y + (_areaHome.Y - fix.MapY) / perUnit;
        FarmPlaceNow();
        var old = _farmPlace;
        bool same = old != null && old.Map == fix.Map && old.HomeX == _areaHome.X && old.HomeY == _areaHome.Y
                    && Math.Sqrt(Math.Pow(old.X - x, 2) + Math.Pow(old.Y - y, 2)) < 2500;
        var place = same ? old! with { X = old!.X * 0.8 + x * 0.2, Y = old.Y * 0.8 + y * 0.2 }
                         : new FarmPlace(fix.Map, x, y, _areaHome.X, _areaHome.Y);
        _farmPlace = place;
        if (same && Math.Sqrt(Math.Pow(old!.X - place.X, 2) + Math.Pow(old.Y - place.Y, 2)) < 100)
            return; // under a metre: not written again
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FarmPlacePath)!);
            File.WriteAllText(FarmPlacePath, JsonSerializer.Serialize(place));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (!same)
            _log($"🧭 Farm alanının haritadaki yeri öğrenildi ({fix.Map}: {x / 100:0}, {y / 100:0}); satıştan sonra buraya dönülecek.");
    }

    /// <summary>The start's M map look going on.</summary>
    private bool _locating;
    private TimeSpan _locateSince;
    private static readonly TimeSpan LocateMost = TimeSpan.FromSeconds(12);

    /// <summary>The start's step "M": the map opened, the place read and told, closed (true: busy, the brain waits).</summary>
    private bool LocateTick(Frame frame, TimeSpan now, VisionBrain brain)
    {
        if (!_locating)
        {
            if (brain.Starting != VisionBrain.StartStep.Map)
                return false;
            if (_sellTrip != SellTrip.None || !Directory.Exists(_terrain.Folder) || Directory.GetFiles(_terrain.Folder, "*.yollar.png").Length == 0)
            {
                _log("🧭 M haritasına bakılamıyor (kayıtlı harita yolları yok); farma geçiliyor.");
                brain.MapLooked();
                return false;
            }
            if (_mapLook != MapLook.None)
                return true; // a map look of before still closing
            _locating = true;
            _locateSince = now;
            _tripMap = null;
            _tripWorld = null;
            _tripFrom = null;
            _tripCant = null;
            var release = new List<BotAction>();
            brain.Pause(release);
            Enqueue(release);
            _log("🧭 Başlangıç: M haritasında nerede olunduğuna bakılıyor (farm yerini öğrenmek için).");
            OpenMap(now);
            return true;
        }
        // Hit meanwhile (the brain left the step): the map closed, fought.
        bool broken = brain.Starting != VisionBrain.StartStep.Map;
        if (!broken)
            MapTick(frame, now, brain);
        bool found = _bigFix != null;
        if (found || broken || _tripCant != null || now - _locateSince > LocateMost)
        {
            if (found && _bigFix is { } fix)
            {
                double? metres = FarmPlaceNow() is { } farm && farm.Map == fix.Map
                    ? Math.Sqrt(Math.Pow(fix.X - farm.X, 2) + Math.Pow(fix.Y - farm.Y, 2)) / 100 : null;
                string near = metres is double m ? $"; farm alanının ortasına {m:0} m" : "";
                // Far from the area by the M map: gone back by the road at once, the little map's place not waited for
                // (2026-12-13 02:46: started by the town, the area 188 m off; the little map's place lost, nothing done).
                _farAtStart = metres is double far && FarFromArea(far, Profile.LeashMeters) ? (far, now) : null;
                _log($"🧭 Haritada yer: {fix.Map} ({fix.X / 100:0}, {fix.Y / 100:0}){near}.");
            }
            else if (broken)
                _log("🧭 M haritasına bakarken vuruldu; harita kapatıldı, satışa gidilince yeniden bakılacak.");
            else
                _log($"🧭 M haritasında yer bulunamadı ({_tripCant ?? "zaman aşımı"}); satışa gidilince yeniden bakılacak.");
            _tripCant = null;
            _locating = false;
            if (_mapLook is MapLook.Open or MapLook.Opening)
                CloseMap(now);
            brain.MapLooked();
            return false;
        }
        return true;
    }
}
