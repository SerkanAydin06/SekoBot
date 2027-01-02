using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>
/// Out of the game now and then (the user: "1 saatte bir 10 dakika çıkış yap ya da 2 saatte bir 15 dk"): after
/// <see cref="Config.BotProfile.LogoutPlayMin"/> minutes of farming nothing new is gathered, what attacks is fought and
/// a quiet spot reached ("önce etraftaki mobları bitirsin, saldıran kimse yok ise çıkış yapsın"); then the game menu's
/// "Oturumu kapat" takes the game to its login screen, waited on for <see cref="Config.BotProfile.LogoutRestMin"/>
/// minutes; then the login is pressed and the same character farms on where it was. The times are the user's, as set.
/// </summary>
internal sealed partial class MainForm
{
    private enum RestStage { None, Quieting, LoggingOut, Resting }

    private RestStage _rest = RestStage.None;
    private TimeSpan _played = TimeSpan.Zero;
    private DateTime _lastPlayTick = DateTime.MinValue, _restStageAt = DateTime.MinValue, _restUntil = DateTime.MinValue, _logoutPressedAt = DateTime.MinValue, _menuOpenedAt = DateTime.MinValue;
    private bool _quietLongTold, _playedGoneOn;

    /// <summary>Logging out took longer than this: the break is left out, the farm goes on.</summary>
    internal static readonly TimeSpan LogoutTimeout = TimeSpan.FromSeconds(75);

    /// <summary>A break out of the game going on (the login and the resume wait for it).</summary>
    private bool Resting => _rest != RestStage.None;

    /// <summary>On the way out of the game for a break.</summary>
    private bool LeavingForBreak => _rest is RestStage.Quieting or RestStage.LoggingOut;

    /// <summary>When a break noted before PARDUS restarted ends; null: none, over, or a time no break lasts (the clock was set).</summary>
    internal static DateTime? StillResting(DateTime? noted, DateTime now) => noted is { } until && until > now && until - now <= TimeSpan.FromHours(3) ? until : null;

    private void RestTick()
    {
        if (_engine is not { } e)
            return;
        var now = DateTime.Now;
        var world = e.World;
        bool onLogin = world != null && BotEngine.IsLoginScreen(world.MapName);
        switch (_rest)
        {
            case RestStage.None:
                // Asked for by what was seen or said (a black-listed player, someone recording): with the breaks off too.
                if (!_updatingAll && e.TakeLeave() is { } why && Farming(e))
                {
                    _rest = RestStage.Quieting;
                    _restStageAt = now;
                    _quietLongTold = false;
                    string leaving = $"🚪 {why}: {Math.Max(1, _profile.LogoutRestMin)} dakika oyundan çıkılıyor (önce saldıranlar bitirilecek).";
                    WriteLog(leaving);
                    e.Notify(leaving);
                    return;
                }
                if (TurnOver(e, now))
                {
                    _rest = RestStage.Quieting;
                    _restStageAt = now;
                    _quietLongTold = _activityStopping = false;
                    _leftWork = null;
                    return;
                }
                if (!_profile.LogoutBreaks)
                {
                    _played = TimeSpan.Zero;
                    _lastPlayTick = DateTime.MinValue;
                    return;
                }
                // Farming time only (a stop, a sale trip in between: the clock waits while stopped).
                if (e.BotRunning && _lastPlayTick != DateTime.MinValue && now - _lastPlayTick < TimeSpan.FromSeconds(10))
                    _played += now - _lastPlayTick;
                _lastPlayTick = e.BotRunning ? now : DateTime.MinValue;
                // Only what an update of PARDUS interrupted: after a break in this same run it begins from 0.
                if (e.TakeKeptPlayed() is { } kept && !_playedGoneOn)
                    _played += BotEngine.GoOnPlayed(kept, _profile.LogoutPlayMin);
                _playedGoneOn |= e.BotRunning && _played > TimeSpan.FromMinutes(1);
                e.PlayedSinceBreak = _played;
                if (_updatingAll || !e.BotRunning || _played < TimeSpan.FromMinutes(Math.Max(1, _profile.LogoutPlayMin)))
                    return;
                _rest = RestStage.Quieting;
                _restStageAt = now;
                _quietLongTold = false;
                WriteLog($"☕ {_profile.LogoutPlayMin} dakika çalışıldı: {_profile.LogoutRestMin} dakika oyundan çıkılacak. Önce saldıranlar bitirilip sakin bir yere çekiliniyor.");
                return;

            case RestStage.Quieting:
                if (ActivityLeft(e) is { } left)
                {
                    if (!left)
                        return;
                    _rest = RestStage.LoggingOut;
                    _restStageAt = now;
                    _logoutPressedAt = DateTime.MinValue;
                    WriteLog("🔁 Hesap değişimi: oyundan çıkılıyor (Oturumu kapat).");
                    return;
                }
                if (!e.BotRunning)
                {
                    // Stopped meanwhile (by the user, Telegram…): no break now.
                    e.QuietFor(null);
                    EndRest(null);
                    return;
                }
                if (!e.QuietFor(_turnTo != null ? "🔁 Hesap değişimi" : "☕ Oyundan çıkış molası"))
                {
                    if (!_quietLongTold && now - _restStageAt > TimeSpan.FromMinutes(5))
                    {
                        _quietLongTold = true;
                        WriteLog("☕ Oyundan çıkmak için sakin an bekleniyor: moblar hâlâ saldırıyor; bot dövüşmeye devam ediyor.");
                    }
                    return;
                }
                _leftWork = FarmMode;
                Remember(e);
                e.QuietFor(null);
                StopBot(_turnTo != null ? "hesap değişimi" : "oyundan çıkış molası", hold: true);
                _rest = RestStage.LoggingOut;
                _restStageAt = now;
                _logoutPressedAt = DateTime.MinValue;
                WriteLog("☕ Sakin bir yerdeyiz; oyundan çıkılıyor (Oturumu kapat).");
                return;

            case RestStage.LoggingOut:
                if (onLogin && _turnTo is { } next)
                {
                    EndRest(null);
                    _turnTo = next;
                    TakeTurn(e);
                    return;
                }
                if (onLogin)
                {
                    _rest = RestStage.Resting;
                    _restUntil = now + TimeSpan.FromMinutes(Math.Max(1, _profile.LogoutRestMin));
                    if (_resume is { } later)
                        _resume = later with { Rest = _restUntil }; // on disk: an update in the break goes on waiting
                    string text = $"☕ Oyundan çıkıldı; {_profile.LogoutRestMin} dakika giriş ekranında beklenecek, {_restUntil:HH:mm}'de yeniden girilecek.";
                    WriteLog(text);
                    e.Notify(text);
                    return;
                }
                if (now - _restStageAt > LogoutTimeout)
                {
                    WriteLog("☕ Oyundan çıkılamadı ('Oturumu kapat' görünmedi ya da çalışmadı); " +
                             (_turnTo != null ? $"bu hesapla devam, hesap değişimi {TurnAgainAfter.TotalMinutes:0} dakika sonra yeniden denenecek." : "mola atlandı, farma devam."));
                    _turnNotBefore = now + TurnAgainAfter;
                    if (e.GameMenuButton(BotEngine.LogoutKey) != null)
                        e.OpenGameMenu(); // the menu shut again
                    _resume = null;
                    EndRest(_leftWork != null ? e : null, _leftWork ?? FarmMode);
                    return;
                }
                // Pressed: the game may count down before it lets go (not pressed again meanwhile — Esc would stop it).
                if (now - _logoutPressedAt < TimeSpan.FromSeconds(20) || now - _restStageAt < TimeSpan.FromSeconds(1))
                    return;
                if (e.GameMenuButton(BotEngine.LogoutKey) is { } logout)
                {
                    e.PressMenuButton(logout, BotEngine.LogoutKey);
                    _logoutPressedAt = now;
                }
                else if (now - _menuOpenedAt >= TimeSpan.FromSeconds(5))
                {
                    e.OpenGameMenu();
                    _menuOpenedAt = now;
                }
                return;

            case RestStage.Resting:
                if (world != null && !onLogin && world.MapName.Length > 0 && !world.MapName.StartsWith('_') && e.CharSelectNow() == null)
                {
                    // Back in the game before the time (logged in by hand): the break is over.
                    WriteLog("☕ Oyuna elle girildi; mola bitti.");
                    _resume = null;
                    EndRest(null);
                    return;
                }
                if (now < _restUntil)
                    return;
                WriteLog("☕ Mola bitti; giriş yapılıp kaldığı yerden devam edilecek.");
                e.KickedWhileWorking = true; // the login is pressed (as after a maintenance), then the work resumed
                EndRest(null);
                return;
        }
    }

    /// <summary>
    /// The farm stopped only for a while and coming back by itself: an out-of-game break, or kicked to the login screen
    /// (maintenance, the connection lost) with the login on. Shown as working (the user: "molada iken bot çalışmıyor
    /// gibi neden? sonuçta bot hâlâ çalışıyor").
    /// </summary>
    private bool WaitingToGoOn => _engine is { BotRunning: false } e && (_resume?.Mode ?? _lastWork ?? _mode) == FarmMode
        && (_rest is RestStage.LoggingOut or RestStage.Resting || _profile.AutoLogin && (_resume != null || e.KickedWhileWorking) && e.SessionHeld);

    /// <summary>Any work (the market, fishing too) that begins by itself once the game is open and logged in.</summary>
    private bool GoingBack => _profile.AutoLogin && _resume is { Work: true } && (_engine is not { } e || !e.BotRunning && !e.Fishing && !e.ScanningMarket);

    /// <summary>What it waits for, in words.</summary>
    private string WaitingText() =>
        _rest == RestStage.Resting ? $"☕ Molada · {_restUntil:HH:mm}'de oyuna girilip devam edilecek"
        : _turnTo != null ? "🔁 Sıradaki hesaba geçiliyor"
        : _rest == RestStage.LoggingOut ? "☕ Mola için oyundan çıkılıyor"
        : "⏳ Oyuna yeniden girilip kaldığı yerden devam edilecek";

    /// <summary>The user stopped while the farm waits to go on: the break / the way back given up, the run ended. False: nothing waited.</summary>
    private bool CancelGoingOn(string reason)
    {
        PinnedCancel();
        WorkOverForget();
        // A change of account out of the market, fishing or nothing at all: nothing of a farm's break waits there.
        if (_turnTo != null && _rest == RestStage.LoggingOut && !WaitingToGoOn)
            _rest = RestStage.None;
        _turnTo = null;
        if (!WaitingToGoOn && GoingBack)
        {
            _resume = null;
            _launcherStarted = false;
            if (_engine is { } there)
                there.KickedWhileWorking = false;
            LetGoGameTurn();
            _stopReason = reason;
            WriteLog("⏹ Vazgeçildi; oyuna girilince iş kendiliğinden başlamayacak.");
            UpdateControls();
            UpdateStats();
            return true;
        }
        if (!WaitingToGoOn || _engine is not { } e)
            return false;
        _rest = RestStage.None;
        _played = TimeSpan.Zero;
        _lastPlayTick = DateTime.MinValue;
        _resume = null;
        e.KickedWhileWorking = false;
        e.EndHeldSession(reason);
        _stopReason = reason;
        WriteLog("⏹ Bekleme iptal edildi; oyuna yeniden girilmeyecek, bot durdu.");
        UpdateControls();
        UpdateStats();
        return true;
    }

    /// <summary>The break over; with <paramref name="farmOn"/> the farm started again at once (no logout happened).</summary>
    private void EndRest(BotEngine? goOn, int work = FarmMode)
    {
        _rest = RestStage.None;
        _played = TimeSpan.Zero;
        _lastPlayTick = DateTime.MinValue;
        _turnTo = null;
        if (goOn != null && !StartWork(goOn, work, "Oyundan çıkılamadı") && work != FarmMode)
            _notBegun = (work, DateTime.Now, DateTime.Now);
    }
}
