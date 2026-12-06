using System.Text.Json;
using SekoBot.Capture;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: back up in town after dying twice (see <see cref="VisionBrain.DeathsClose"/>) and walked back to the
/// farm area. For that the farm area's middle is kept on the map too (world units): learnt each time the M map is read
/// near it (on the way to the seller), kept in a file with the little map's middle it belongs to. In town the little
/// map's place is put right by the M map (<see cref="MinimapTracker.Relocate"/>), the way back found along the roads.
/// </summary>
internal sealed partial class BotEngine
{
    /// <summary>The farm area's middle on the map (world units) and on the little map (the area it belongs to).</summary>
    internal sealed record FarmPlace(string Map, double X, double Y, int HomeX, int HomeY);
    private FarmPlace? _farmPlace;
    private bool _farmPlaceRead;
    private static string FarmPlacePath => Path.Combine(Config.ProfileStore.Directory, "gorunum-alan-yeri.json");
    /// <summary>Learnt only this near the farm area's middle (the little map's place is surest there: its marks).</summary>
    private const double FarmPlaceNear = 60;
    /// <summary>"Şehirde yeniden başla" clicked: once back up, the way back walked.</summary>
    private bool _townBack;
    /// <summary>The trip is the way back from the town (not a sale).</summary>
    private bool _tripTown;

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

    /// <summary>The way back from the town can be found: the farm area's place and the map's roads known.</summary>
    private bool TownBackKnown() => FarmPlaceNow() is { } place && _terrain.RoadsOf(place.Map) != null;

    /// <summary>The M map read near the farm area: its middle's place on the map learnt (averaged over the looks).</summary>
    private void LearnFarmPlace(BigFix fix, int height)
    {
        if (!_areaChecked || _mapTracker.Away || !_mapTracker.Known)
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
            _log($"🧭 Farm alanının haritadaki yeri öğrenildi ({fix.Map}: {x / 100:0}, {y / 100:0}); ölünce şehirden buraya dönülebilecek.");
    }

    /// <summary>In town (taken there at once): the little map's place put right by the M map (false: it can't be).</summary>
    private bool RelocateFromTown(string map, double x, double y, int height)
    {
        if (FarmPlaceNow() is not { } farm)
        {
            _tripCant = "farm alanının haritadaki yeri bilinmiyor";
            return false;
        }
        if (farm.Map != map)
        {
            _tripCant = $"şehir başka bir haritada ({map}; farm alanı {farm.Map})";
            return false;
        }
        double perUnit = MinimapTracker.PixelsPerMetre(height) / 100;
        _mapTracker.Relocate(farm.HomeX + (int)Math.Round((x - farm.X) * perUnit), farm.HomeY + (int)Math.Round((y - farm.Y) * perUnit));
        _log($"🧭 Şehirde yer M haritasından bulundu; farm alanına {Math.Sqrt(Math.Pow(x - farm.X, 2) + Math.Pow(y - farm.Y, 2)) / 100:0} m.");
        return true;
    }

    /// <summary>Each tick: "Şehirde yeniden başla" clicked → the little map's place forgotten; back up → walked back.</summary>
    private void TownTick(TimeSpan now, VisionBrain brain)
    {
        if (brain.TakeWentToTown())
        {
            _mapTracker.Teleported();
            _mapFix = null;
            _townBack = true;
            // A trip on the way (to the seller or back) is over: the way back from the town instead.
            if (_sellTrip != SellTrip.None)
            {
                _sellTrip = SellTrip.None;
                brain.StopTrip();
            }
        }
        if (!_townBack || brain.Dead || _sellTrip != SellTrip.None)
            return;
        _townBack = false;
        if (FarmPlaceNow() is not { } farm)
        {
            _log("🧭 Şehirde yeniden başlandı ama farm alanının yeri bilinmiyor; bot durduruluyor.");
            _townStop = "şehirde yeniden başlandı, farm alanının yeri bilinmiyor";
            return;
        }
        _tripFrom = (farm.X, farm.Y);
        _tripMap = farm.Map;
        _tripCant = null;
        _mapMissShot = false;
        _tripTown = true;
        _log("🧭 Şehirden farm alanına dönülecek (can dolunca); yer M haritasından bulunuyor.");
        GoBack(now);
    }

    /// <summary>Set when the bot must stop over the town (read and cleared by the tick).</summary>
    private string? _townStop;

    /// <summary>The farm area's place not known yet: the M map looked at once in a calm moment near it (this run).</summary>
    private bool _locateTried, _locating;
    private TimeSpan _locateSince;
    private static readonly TimeSpan LocateMost = TimeSpan.FromSeconds(12);

    /// <summary>The look at the M map for the farm area's place (true: busy, the brain waits).</summary>
    private bool LocateTick(Frame frame, TimeSpan now, VisionBrain brain)
    {
        if (!_locating)
        {
            if (_locateTried || _sellTrip != SellTrip.None || _mapLook != MapLook.None || !brain.Calm || brain.Looking
                || brain.Starting != VisionBrain.StartStep.Done || !_mapTracker.Known || _mapTracker.Away
                || !_areaChecked || FarmPlaceNow() != null || _mapFix is not { } fix
                || Math.Sqrt(Math.Pow(fix.X - _areaHome.X, 2) + Math.Pow(fix.Y - _areaHome.Y, 2)) / MinimapTracker.PixelsPerMetre(frame.Height) > FarmPlaceNear
                || !Directory.Exists(_terrain.Folder) || Directory.GetFiles(_terrain.Folder, "*.yollar.png").Length == 0)
                return false;
            _locateTried = _locating = true;
            _locateSince = now;
            _tripMap = null;
            _tripWorld = null;
            _tripFrom = null;
            var release = new List<BotAction>();
            brain.Pause(release);
            Enqueue(release);
            _log("🧭 Farm alanının haritadaki yeri öğreniliyor (M haritasına bir kez bakılıyor; ölünce şehirden dönebilmek için).");
            OpenMap(now);
            return true;
        }
        MapTick(frame, now, brain);
        bool learnt = FarmPlaceNow() != null;
        if (learnt || _tripCant != null || now - _locateSince > LocateMost)
        {
            if (!learnt)
                _log($"🧭 Farm alanının haritadaki yeri öğrenilemedi ({_tripCant ?? "M haritasında yer bulunamadı"}); satışa gidilince yeniden denenecek.");
            _tripCant = null;
            _locating = false;
            if (_mapLook is MapLook.Open or MapLook.Opening)
                CloseMap(now);
            return false;
        }
        return true;
    }
}
