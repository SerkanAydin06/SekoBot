using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Vision;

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

    /// <summary>The death window seen since (null: not seen at the last look).</summary>
    private TimeSpan? _deathSeenSince;
    /// <summary>The death window seen this long before the engine's work is dropped for it (one picture was once taken
    /// for it while farming).</summary>
    internal static readonly TimeSpan DeathSure = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The death window this look: seen <see cref="DeathSure"/> while the bot runs, the engine's own work (the bag, the
    /// rest after throwing, the potion key, the M map's look at the start, the selling) dropped at once, the brain left to
    /// revive. True: dead (sure).
    /// </summary>
    private bool DeathTick(DeathWindow death, TimeSpan now, bool blurred)
    {
        if (death == DeathWindow.None || !BotRunning)
        {
            _deathSeenSince = null;
            return false;
        }
        _deathSeenSince ??= now;
        if (now - _deathSeenSince.Value < DeathSure)
            return false;
        var dropped = new List<string>();
        if (_bag?.Active == true)
        {
            Enqueue(_bag.Abort("karakter öldü", blurred));
            _bagNext = now + TimeSpan.FromMinutes(1);
            dropped.Add("çanta boşaltma");
        }
        if (now < _restUntil)
            _restUntil = TimeSpan.Zero;
        if (_visionPotions?.Active == true)
        {
            _visionPotions.Reset();
            dropped.Add("iksiri tuşa koyma");
        }
        if (_locating && _visionBrain is { } brain)
        {
            _locating = false;
            if (_mapLook is MapLook.Open or MapLook.Opening)
                CloseMap(now);
            brain.MapLooked();
            dropped.Add("M haritasına bakma");
        }
        if (_sell?.Active == true)
        {
            Enqueue(_sell.Abort("karakter öldü", blurred));
            dropped.Add("satış");
        }
        if (dropped.Count > 0)
            _log($"💀 Ölüm penceresi görüldü; yarıda bırakıldı: {string.Join(", ", dropped)}.");
        return true;
    }

    /// <summary>After the work using a window ends, its own closing let finish this long first (a press of the same
    /// key on a window just closing would open it again).</summary>
    private static readonly TimeSpan WindowsAfterUse = TimeSpan.FromSeconds(3);
    private TimeSpan _windowsUsedAt = TimeSpan.FromDays(-1);

    /// <summary>Something of the bot's uses the game's windows now (the look at C / I, the bag emptied, a potion put on its
    /// key, the seller, an item taught, a stall read, the windows closed at the start or before a trip).</summary>
    private bool WindowsInUse(VisionBrain brain) =>
        brain.Looking || _bag?.Active == true || _visionPotions?.Active == true || _sellTrip == SellTrip.Selling
        || _sell?.Active == true || Volatile.Read(ref _teaching) == 1 || ReadingStall || _clearFrom != null || _tripClearUntil != null;

    /// <summary>
    /// A window left open while the bot uses none: closed (its own key, or Esc). Looked at in every state while the bot
    /// runs (the user, 2026-12-14: "farm yaparken, satış yaparken, yürürken, eşya atarken hiç bir koşulda ihtiyaç olmadığı
    /// sürece … kapalı kalmalı"; seen: the C window open over the play the whole way to the seller, the watcher
    /// let alone on a trip, while dead, at the start and whenever the engine's own work took the tick).
    /// </summary>
    private void WindowWatchTick(Frame frame, TimeSpan now, BotProfile profile, bool blurred, VisionBrain brain)
    {
        if (WindowsInUse(brain))
            _windowsUsedAt = now;
        if (now - _windowsLookedAt < WindowsEvery)
            return;
        _windowsLookedAt = now;
        if (!BotRunning || Paused || now - _windowsUsedAt < WindowsAfterUse)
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
