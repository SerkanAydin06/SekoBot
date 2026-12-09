using SekoBot.Capture;
using SekoBot.Config;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: during the farm the screen is looked over every few seconds for a window the bot isn't using (the
/// user: "farm yaparken karakter panele açık kalmış… ihtiyaç olmadığı sürece açık kalmaması gereken paneller"). The
/// character window and the inventory open and close with the same key: a press the game missed (the start's look read
/// nothing, "iki kez bakıldı") turned the closing press into an opening one and the window stayed over the play.
/// </summary>
internal sealed partial class BotEngine
{
    private TimeSpan _windowsLookedAt = TimeSpan.FromDays(-1);
    private string? _windowSeen;
    private int _windowSeenTimes;
    private readonly Dictionary<string, TimeSpan> _windowToldAt = [];
    /// <summary>Looked at this often; a window closed once seen this many looks in a row (one closing fades a moment).</summary>
    private static readonly TimeSpan WindowsEvery = TimeSpan.FromSeconds(2);
    private const int WindowSeenTimes = 2;

    /// <summary>The windows watched during the farm (the Esc menu and the game's own windows are closed elsewhere; the
    /// M map is the bot's on its way).</summary>
    private static readonly string[] Watched = ["karakter penceresi", "envanter", "eşya menüsü", "satıcı penceresi"];

    /// <summary>A window left open while the bot uses none: closed (its own key, or Esc).</summary>
    private void WindowWatchTick(Frame frame, TimeSpan now, BotProfile profile, bool blurred, VisionBrain brain)
    {
        if (now - _windowsLookedAt < WindowsEvery)
            return;
        _windowsLookedAt = now;
        // On the way (to the seller, back to the area) too: an inventory left open there lay over the little map, the
        // place stood still while walking on (2026-12-09).
        bool onTheWay = _sellTrip is SellTrip.Going or SellTrip.Back && _mapLook is MapLook.None or MapLook.Open;
        if (!BotRunning || brain.Looking || brain.Dead || brain.Starting != VisionBrain.StartStep.Done || _bag?.Active == true
            || _sellTrip != SellTrip.None && !onTheWay || _mapLook != MapLook.None && !onTheWay || _visionPotions?.Active == true || _clearFrom != null)
        {
            (_windowSeen, _windowSeenTimes) = (null, 0);
            return;
        }
        var open = OpenWindows(frame, blurred, profile.Keys).FirstOrDefault(o => Watched.Contains(o.Name));
        if (open.Name == null)
        {
            (_windowSeen, _windowSeenTimes) = (null, 0);
            return;
        }
        _windowSeenTimes = open.Name == _windowSeen ? _windowSeenTimes + 1 : 1;
        _windowSeen = open.Name;
        if (_windowSeenTimes < WindowSeenTimes)
            return;
        (_windowSeen, _windowSeenTimes) = (null, 0);
        if (!_windowToldAt.TryGetValue(open.Name, out var told) || now - told >= TimeSpan.FromMinutes(5))
        {
            _windowToldAt[open.Name] = now;
            _log($"🪟 Açık kalan {open.Name} kapatılıyor (bot kullanmıyordu).");
        }
        Enqueue([open.Close]);
    }
}
