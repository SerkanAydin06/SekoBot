using System.Text.Json;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: the farm areas kept by name (<see cref="VisionAreas"/>). The one chosen not known on the little map
/// where the bot is: walked to by the M map and the roads (the user, 2026-12-09: "nerde olursak olalım bot o alana gidip
/// farma başlamalı"), never made anew here. Another one chosen while the bot runs: switched to.
/// </summary>
internal sealed partial class BotEngine
{
    private TimeSpan _areaGoNext;
    private int _areaGoFails;
    /// <summary>Tried this many times to walk to the chosen area; still not there: the bot stopped (the user told).</summary>
    private const int AreaGoTries = 3;
    private static readonly TimeSpan AreaGoAgain = TimeSpan.FromMinutes(2);

    /// <summary>Another area chosen in the settings: the one in use written, the chosen one looked for.</summary>
    private void SwitchArea(TimeSpan now)
    {
        if (_areaChecked)
        {
            try { _areaSaving?.Wait(TimeSpan.FromSeconds(2)); }
            catch (AggregateException) { }
            SaveVisionArea(now);
            try { _areaSaving?.Wait(TimeSpan.FromSeconds(2)); }
            catch (AggregateException) { }
        }
        _areaName = VisionAreas.Selected;
        _savedArea = VisionAreaFile.Load(VisionAreas.BinPath(_areaName));
        _areaChecked = false;
        _areaSure = false;
        _areaDoubted = false;
        _areaLookFrom = null;
        _areaMissing = false;
        _areaGoNext = TimeSpan.Zero;
        _areaGoFails = 0;
        _farmPlaceRead = false;
        _farmPlace = null;
        _areaHome = Point.Empty;
        _mapTracker.Reset();
        _mapFix = null;
        _homeTripNext = TimeSpan.Zero;
        _log(_savedArea is { Marks.Count: > 0 }
            ? $"🧭 Farm alanı değiştirildi: \"{_areaName}\". Burası değilse M haritasından yolu bulunup oraya gidilecek."
            : $"🧭 Yeni farm alanı: \"{_areaName}\". Karakterin şu anki yeri bu alan olarak kaydediliyor.");
    }

    /// <summary>
    /// Came back up in the town ("Şehirde yeniden başla"): on a trip, its way found again from here; else the farm area
    /// looked for as at a start in the town (not known on the little map: walked to by the M map).
    /// </summary>
    private void BackUpInTown(TimeSpan now)
    {
        if (_sellTrip != SellTrip.None)
        {
            _log("🏙 Şehirde dirilindi; yol buradan yeniden bulunuyor.");
            FindAgain(now);
            return;
        }
        _areaChecked = false;
        _areaSure = false;
        _areaLookFrom = null;
        _areaMissing = false;
        _areaGoNext = TimeSpan.Zero;
        _areaGoFails = 0;
        _mapTracker.Reset();
        _mapFix = null;
        _log("🏙 Şehirde dirilindi; farm alanı küçük haritada aranıyor, yoksa M haritasından yolu bulunup gidilecek.");
    }

    /// <summary>The chosen area's place on the M map, read from its file.</summary>
    private static FarmPlace? AreaPlace(string name)
    {
        try
        {
            string path = VisionAreas.PlacePath(name);
            return File.Exists(path) ? JsonSerializer.Deserialize<FarmPlace>(File.ReadAllText(path)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>The chosen area not here: the way there found on the M map and walked (tried again a few times).</summary>
    private void GoToAreaIfDue(TimeSpan now, VisionBrain brain)
    {
        if (!_areaMissing || _areaChecked || _sellTrip != SellTrip.None || _bag?.Active == true || brain.Dead
            || brain.Starting != VisionBrain.StartStep.Done || _locating || now < _areaGoNext)
            return;
        if (AreaPlace(_areaName) is not { } place)
        {
            _visionStop = $"seçili farm alanı \"{_areaName}\" burada değil ve haritadaki yeri bilinmiyor; karakteri oraya götürüp botu yeniden başlat";
            return;
        }
        if (!SellRoadsKnown())
        {
            _visionStop = $"seçili farm alanı \"{_areaName}\" burada değil ve oraya gidecek yol kaydı yok; karakteri oraya götürüp botu yeniden başlat";
            return;
        }
        if (_areaGoFails >= AreaGoTries)
        {
            _visionStop = $"seçili farm alanına (\"{_areaName}\") {AreaGoTries} denemede gidilemedi; karakteri oraya götürüp botu yeniden başlat";
            return;
        }
        _areaGoFails++;
        _areaGoNext = now + AreaGoAgain;
        _sellTrip = SellTrip.Back;
        _homeTrip = true;
        _homeMap = place.Map;
        _backTries = 0;
        _tripWorld = null;
        _tripFrom = (place.X, place.Y);
        _tripMap = null;
        _tripCant = null;
        _mapMissShot = false;
        brain.StopTrip();
        var release = new List<BotAction>();
        brain.Pause(release);
        Enqueue(release);
        _log($"🧭 Seçili farm alanına (\"{_areaName}\", {place.Map} haritası) gidiliyor; yol M haritasından bulunuyor.");
        Camera(now, down: true);
        OpenMap(now);
    }
}
