using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: before the farm the screen is looked over once and every window left open closed first (the user:
/// "farma başlamadan önce bi kez genel kontrol yapması lazım. Açık olan pencere var mı diye. Envanter, karakter
/// penceresi, esc menüsü, pop up gibi"): the inventory pressed I again would have closed instead of opened at the
/// start's look, a window over the play hides mobs and items.
/// </summary>
internal sealed partial class BotEngine
{
    private TimeSpan? _clearFrom;
    private TimeSpan _clearNext;
    private int _clearQuiet;
    private readonly List<string> _cleared = [];
    /// <summary>Given up after this long (a window it can't close: told, the farm starts anyway).</summary>
    private static readonly TimeSpan ClearMost = TimeSpan.FromSeconds(15), ClearGap = TimeSpan.FromMilliseconds(800);

    /// <summary>The check before the farm begun (the bot started).</summary>
    private void BeginClear(TimeSpan now)
    {
        _clearFrom = now;
        _clearNext = now + TimeSpan.FromMilliseconds(500); // the game in front first
        _clearQuiet = 0;
        _cleared.Clear();
    }

    /// <summary>
    /// The windows open on this screen, the first to close first, each with how it is closed: a game window over the play
    /// (its X), the Esc menu and the other windows that blur the play (Esc), the shop and an item's menu (Esc), the M map
    /// (M), the inventory (I), the character window (C).
    /// </summary>
    internal static List<(string Name, BotAction Close)> OpenWindows(Frame frame, bool blurred, KeyBindings keys)
    {
        var open = new List<(string, BotAction)>();
        if (ScreenPopup.Find(frame) is var (x, _))
            open.Add(("oyunun açtığı pencere", new ClickAction(x)));
        if (blurred && ScreenGameMenu.Open(frame))
            open.Add(("Esc menüsü", new KeyTapAction(keys.CloseWindow)));
        else if (ScreenShop.Open(frame))
            open.Add(("satıcı penceresi", new KeyTapAction(keys.CloseWindow)));
        else if (blurred)
            open.Add(("soru penceresi", new KeyTapAction(keys.CloseWindow)));
        if (ScreenItemMenu.Open(frame))
            open.Add(("eşya menüsü", new KeyTapAction(keys.CloseWindow)));
        if (ScreenBigMap.Find(frame) != null)
            open.Add(("M haritası", new KeyTapAction(keys.Map)));
        if (ScreenInventory.Open(frame))
            open.Add(("envanter", new KeyTapAction(keys.Inventory)));
        if (ScreenCharacter.Cut(frame).Numbers is { Count: 3 } n && n[0] is >= 1 and <= 250)
            open.Add(("karakter penceresi", new KeyTapAction(keys.Character)));
        return open;
    }

    /// <summary>While the screen is cleared before the farm: one window closed at a time, looked at again after (true: the
    /// brain waits).</summary>
    private bool ClearTick(Frame frame, TimeSpan now, BotProfile profile, bool blurred)
    {
        if (_clearFrom is not { } from)
            return false;
        if (now < _clearNext)
            return true;
        var open = OpenWindows(frame, blurred, profile.Keys);
        if (open.Count == 0)
        {
            // Nothing seen twice in a row (a window closing fades a moment): the farm begins.
            if (++_clearQuiet < 2)
            {
                _clearNext = now + TimeSpan.FromMilliseconds(400);
                return true;
            }
            _clearFrom = null;
            _log(_cleared.Count == 0 ? "🧹 Başlamadan önce ekran kontrol edildi: açık pencere yok; farma başlanıyor."
                : $"🧹 Başlamadan önce açık pencereler kapatıldı ({string.Join(", ", _cleared)}); farma başlanıyor.");
            return false;
        }
        _clearQuiet = 0;
        if (now - from >= ClearMost)
        {
            _clearFrom = null;
            KeepFrame(frame, "pencere-kapanmadi");
            _log($"🧹 Başlamadan önce şu pencere kapatılamadı: {string.Join(", ", open.Select(o => o.Name).Distinct())}. Farma yine de başlanıyor; " +
                 "kapatamazsan sen kapat. (ekran kaydedildi)");
            return false;
        }
        var (name, close) = open[0];
        if (!_cleared.Contains(name))
            _cleared.Add(name);
        var actions = new List<BotAction>();
        _visionBrain?.Pause(actions);
        actions.Add(close);
        Enqueue(actions);
        _clearNext = now + ClearGap;
        return true;
    }
}
