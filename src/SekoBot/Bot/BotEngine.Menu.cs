using SekoBot.Native;

namespace SekoBot.Bot;

/// <summary>
/// The game freed from its Alt menu. On its own, not in the bot's loop: that one runs on the game's pictures, and in the menu
/// the game draws none, so nothing in it could notice (2027-01-02 04:28: the bot stood for over 20 minutes without a word).
/// </summary>
internal sealed partial class BotEngine
{
    private async Task WatchMenuAsync(CancellationToken cancel)
    {
        var rescue = new MenuRescue();
        var still = new StillGame();
        while (!cancel.IsCancellationRequested)
        {
            await Task.Delay(MenuRescue.Every, cancel);
            var (end, tell) = rescue.Tick(_clock.Elapsed, MenuMode.On(_window.Handle));
            if (end)
                MenuMode.End(_window.Handle);
            if (tell)
                _log("⚠ Oyun penceresi Alt menüsünde takılı kalmıştı (oyun durur, bot göremez); menü kapatıldı.");
            if (still.Tick(GameStillMsNow, BotRunning && !GameMinimized))
                _log($"⚠ Oyun {StillGame.TellMs / 1000} saniyedir hiçbir şey çizmiyor; bot göremediği için duruyor, oyun çizmeye başlayınca devam edecek.");
        }
    }
}
