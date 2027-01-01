using SekoBot.Bot;
using SekoBot.Native;

namespace SekoBot.UI;

/// <summary>
/// GÖRÜNTÜ mode out of the game (the connection lost, a maintenance: the login screen, told from the picture): the bot
/// stopped at once, "Giriş Yap" pressed every few minutes (the game's saved name and password), Enter on the character
/// select, and once in the game the farm gone on with (its counts kept). The memory mode's login reads the game's
/// memory: not used here. (2026-12-10 03:15: thrown out at night, the bot tried 20 minutes to open the inventory, then
/// stopped; the user asked for this.)
/// </summary>
internal sealed partial class MainForm
{
    private bool _visionOut;
    private DateTime _visionLoginSince = DateTime.MinValue, _visionOutSince, _visionPressedAt = DateTime.MinValue,
        _visionEnterAt = DateTime.MinValue, _visionInGameSince = DateTime.MinValue;
    private int _visionLoginTries, _visionEnters;
    /// <summary>The login screen seen this long while the bot works before it counts (a moment's wrong picture isn't).</summary>
    internal static readonly TimeSpan VisionLoginSeen = TimeSpan.FromSeconds(6);
    /// <summary>On the character select (or loading): Enter this often, this many times at most.</summary>
    internal static readonly TimeSpan VisionEnterEvery = TimeSpan.FromSeconds(15);
    internal const int VisionEntersMost = 20;

    /// <summary>Back after an update at the login screen: the logging in gone on with (no farm keys pressed into the login form).</summary>
    private bool VisionStillOut(SekoBot.Bot.BotEngine e)
    {
        if (!_profile.AutoLogin)
            return false;
        var now = DateTime.Now;
        _visionOut = true;
        _visionOutSince = now;
        _visionLoginTries = _visionEnters = 0;
        _visionInGameSince = DateTime.MinValue;
        _visionPressedAt = now - TimeSpan.FromMinutes(Math.Max(1, _profile.AutoLoginMinutes)) + TimeSpan.FromSeconds(10);
        WriteLog($"🔌 Güncellemeden sonra oyun hâlâ giriş ekranında; her {_profile.AutoLoginMinutes:0.#} dakikada bir giriş denenecek, girilince farma devam edilecek.");
        return true;
    }

    private void VisionLoginTick()
    {
        if (!Vision || Resting || _engine is not { } e || !Win32.IsWindow(e.Window.Handle))
            return;
        var now = DateTime.Now;
        var button = e.VisionLoginButton();
        if (button == null)
            _visionLoginSince = DateTime.MinValue;
        else if (_visionLoginSince == DateTime.MinValue)
            _visionLoginSince = now;
        var every = TimeSpan.FromMinutes(Math.Max(1, _profile.AutoLoginMinutes));

        if (e.BotRunning)
        {
            if (button == null || now - _visionLoginSince < VisionLoginSeen)
                return;
            _visionOut = _profile.AutoLogin;
            _visionOutSince = now;
            _visionLoginTries = _visionEnters = 0;
            _visionInGameSince = DateTime.MinValue;
            // The first try in a few seconds, then every few minutes.
            _visionPressedAt = now - every + TimeSpan.FromSeconds(10);
            StopBot("oyundan düşüldü (giriş ekranı)");
            string text = _visionOut
                ? $"🔌 Oyundan düşüldü (giriş ekranı); bot durduruldu. Her {_profile.AutoLoginMinutes:0.#} dakikada bir giriş denenecek " +
                  "(oyunun kayıtlı bilgileriyle; şifreye dokunulmaz), girilince kaldığı yerden devam edilecek."
                : "🔌 Oyundan düşüldü (giriş ekranı); bot durduruldu (otomatik giriş kapalı).";
            WriteLog(text);
            e.Notify(text);
            return;
        }
        if (!_visionOut)
            return;
        if (now - _visionOutSince > ResumeNoteFor)
        {
            _visionOut = false;
            string text = $"🔌 {ResumeNoteFor.TotalHours:0} saattir oyuna yeniden girilemedi; giriş denemesi bırakıldı.";
            WriteLog(text);
            e.Notify(text);
            return;
        }
        if (button is { } login)
        {
            _visionInGameSince = DateTime.MinValue;
            _visionEnters = 0;
            if (_visionLoginTries > 0 && AccountClosedTick(e, _visionPressedAt, now))
                return;
            if (now - _visionPressedAt < every || IpTaken("giriş yapılmıyor"))
                return;
            if (!AccountWritten(e, now))
                return;
            _visionPressedAt = now;
            _visionLoginTries++;
            e.PressVisionLogin(login);
            if (_visionLoginTries == 1 || _visionLoginTries % 10 == 0)
                WriteLog($"🔌 'Giriş Yap'a basıldı ({_visionLoginTries}. deneme); sunucu açılmadıysa {_profile.AutoLoginMinutes:0.#} dakika sonra yeniden.");
            return;
        }
        if (e.VisionInGame())
        {
            if (_visionInGameSince == DateTime.MinValue)
                _visionInGameSince = now;
            if (now - _visionInGameSince < Arrival.Settle)
                return;
            _visionOut = false;
            // An Enter pressed at the character select while the game still loaded opens its chat box once in: closed first
            // (2026-12-13 09:37: the camera's G and F typed into it, the character stood among the mobs, died twice).
            if (_visionEnters > 0)
            {
                e.PressVisionEsc();
                WriteLog("🔌 Oyuna girildi; karakter seçimindeki Enter'ın açtığı sohbet kutusu Esc ile kapatıldı.");
            }
            // The game comes back from its login screen small (2026-12-13 09:37: 1204×688, the M map not known at that
            // size, the way to the farm never found): put back in its place first, as after a restart.
            ArrangeAll();
            StartWork(e, FarmMode, "Oyundan düşmüştü, yeniden girildi");
            return;
        }
        _visionInGameSince = DateTime.MinValue;
        // Neither the login nor the game: the character select (or loading). Enter starts with the character shown.
        if (_visionLoginTries == 0 || now - _visionPressedAt < TimeSpan.FromSeconds(8) || now - _visionEnterAt < VisionEnterEvery
            || _visionEnters >= VisionEntersMost)
            return;
        _visionEnterAt = now;
        _visionEnters++;
        e.PressVisionEnter();
        if (_visionEnters == 1)
            WriteLog("🔌 Giriş ekranı geçildi; karakter seçiminde Enter'a basıldı (seçili karakterle oyuna girilecek).");
    }
}
