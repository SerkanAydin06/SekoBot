using SekoBot.Input;
using SekoBot.Native;
using SekoBot.Vision;

namespace SekoBot.Bot;

internal sealed partial class BotEngine
{
    /// <summary>
    /// The chosen account written into the game's login screen: the name's box clicked, emptied and written, then the
    /// password's (none given: the one the game keeps in that box is left). Null: done; else why not (never with the name or the password in it).
    /// </summary>
    public async Task<string?> WriteAccountAsync(string name, string password)
    {
        if (WithLatestFrame(ScreenLogin.Boxes) is not { } boxes)
            return "giriş ekranındaki kutular bulunamadı";
        if (Profile.InterceptionKeys || Profile.UsbBoardKeys)
        {
            nint layout = InterceptionKeyboard.Layout(_window.Handle);
            if ((name + password).Any(c => InterceptionKeyboard.Character(c, layout) is var v && (v < 0 || (v >> 8) > 7)))
                return "hesap adında ya da şifrede klavyeyle yazılamayan bir harf var";
        }
        bool Here() => VisionLoginButton() != null;
        var input = LoginInput();
        foreach (var (box, text, what) in new[] { (boxes.Name, name, "ad"), (boxes.Password, password, "şifre") })
        {
            if (text.Length == 0)
                continue;
            if (!await RunAsync(input, new ClickAction(BagCleaner.ClickPoint(box), Slow: true, Fast: true, StillWanted: Here), _cts.Token))
                return $"{what} kutusuna tıklanamadı";
            await Task.Delay(PressTime.Vary(350), _cts.Token);
            if (!await RunAsync(input, new TypeTextAction(text, ClearFirst: true) { Hidden = true, StillWanted = Here }, _cts.Token))
                return "yazı oyuna gitmedi (oyun penceresi önde olmalı)";
            await Task.Delay(PressTime.Vary(300), _cts.Token);
        }
        return null;
    }
}
