using System.Diagnostics;
using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>
/// "restart" from Telegram (the user): the game closed and started again from its launcher, logged in with the game's own
/// saved details (the password is never touched) and the same character chosen. A farm going on waits for its sale trip
/// and a quiet spot first (as before an update), then goes on after the login; a bot standing only logs in again.
/// The closing, the launcher and the login are the ones used for the game's updates (<see cref="ResumeTick"/>).
/// </summary>
internal sealed partial class MainForm
{
    private enum RestartStage { None, Selling, Quieting, Closing }
    private RestartStage _restart = RestartStage.None;
    private DateTime _restartStageAt;
    private uint _restartPid;
    private bool _restartWork;
    /// <summary>Which work that is.</summary>
    private int _restartMode;
    /// <summary>"kapat" from Telegram: the same quiet closing, but the game isn't started again.</summary>
    private bool _closeOnly;
    private string _closingCharacter = "";

    /// <summary>The game is closed this long after asking it to close (it may wait on a question): then ended.</summary>
    internal static readonly TimeSpan RestartCloseWait = TimeSpan.FromSeconds(10);

    /// <summary>The Telegram command: the reply (why it can't be done, or what will happen).</summary>
    /// <param name="work">The farm goes on afterwards though the bot stands now (it was pinned).</param>
    /// <param name="atOnce">No sale trip and no quiet spot waited for (the game has no server to do them with).</param>
    private string RestartGameCommand(bool work = false, bool atOnce = false)
    {
        if (_engine is not { } e)
            return "Oyun bağlı değil; yeniden başlatılacak oyun yok.";
        if (!_profile.AutoLogin)
            return "Otomatik giriş kapalı; oyun yeniden başlatılmıyor (ayarlardan açılabilir).";
        _gameFolder ??= GameFolderOf(e.Window.ProcessId);
        if (_gameFolder == null || !File.Exists(Path.Combine(_gameFolder, "Mobile2Launcher.exe")))
            return "Oyunun klasörü (başlatıcısı) bulunamadı; oyun yeniden başlatılmıyor.";
        // (A note to go back to doesn't stop it: seen — restarted, left on the character select, "restart" refused.)
        if (_restart != RestartStage.None || _gameGoneAt != DateTime.MinValue || _closeAskedAt != DateTime.MinValue)
            return "Oyun zaten yeniden başlatılıyor.";
        if (_updating || _updatingAll)
            return "PARDUS güncelleniyor; bitince yeniden dene.";
        if (Resting)
            return "Oyundan çıkış molası sürüyor; mola bitince yeniden dene.";
        var world = e.World;
        bool inGame = world != null && world.MapName.Length > 0 && !BotEngine.IsLoginScreen(world.MapName) && !world.MapName.StartsWith('_');
        string character = inGame && e.CharacterName.Length > 0 ? e.CharacterName
            : e.CharSelectNow() is { Selected.Length: > 0 } select ? select.Selected
            : _resume is { } pending ? pending.Character
            : _lastCharacter.Length > 0 ? _lastCharacter : _profile.LastCharacter;
        if (character.Length == 0)
            return "Hangi karakterle girileceği bilinmiyor; oyun yeniden başlatılmıyor.";
        // Work waiting to go back to (left on the character select after a restart) is still gone back to.
        _restartWork = work || e.BotRunning || e.Fishing || e.ScanningMarket || _resume is { Work: true };
        _restartMode = RunningWork(e) ?? (_resume is { Work: true } waiting ? waiting.Mode : _restartWork ? WorkToGoOn(null, _lastWork, _mode) : _mode);
        _restartPid = e.Window.ProcessId;
        if (atOnce && e.BotRunning)
            StopBot("oyun yeniden başlatılıyor");
        _restart = e.BotRunning && e.SellingNow ? RestartStage.Selling : e.BotRunning ? RestartStage.Quieting : RestartStage.Closing;
        _restartStageAt = DateTime.Now;
        if (_restart == RestartStage.Closing)
            CloseForRestart(e, character);
        string text = "🔄 Oyun yeniden başlatılacak: " + (_restartWork
            ? (e.BotRunning ? "önce satış bitip sakin bir yere çekilinecek, sonra " : "") + $"oyun kapatılıp açılacak, {character} ile girilip kaldığı yerden devam edilecek."
            : $"oyun kapatılıp açılacak, {character} ile girilecek (bot çalışmıyordu; başlatılmayacak).");
        WriteLog(text);
        return text;
    }

    /// <summary>
    /// "kapat" from Telegram (the user): the game closed — a farm going on first ends its sale trip, clears the mobs
    /// around and stops (as before an update) — and not started again; PARDUS stays open for the next command.
    /// </summary>
    private string CloseGameCommand()
    {
        bool waited = _ipBack != null;
        _ipBack = null; // closed for good: not opened again when the address comes back
        if (_engine is not { } e)
            return "Oyun zaten kapalı (bağlı oyun yok)." + (waited ? " Eski IP gelince de açılmayacak." : "");
        if (_restart != RestartStage.None)
            return _closeOnly ? "Oyun zaten kapatılıyor." : "Oyun şu an yeniden başlatılıyor; bitince yeniden dene.";
        if (_updating || _updatingAll)
            return "PARDUS güncelleniyor; bitince yeniden dene.";
        CancelGoingOn("Telegram'dan oyun kapatıldı");
        _closeOnly = true;
        _restartWork = false;
        _restartPid = e.Window.ProcessId;
        _closingCharacter = e.CharacterName.Length > 0 ? e.CharacterName : _lastCharacter;
        _restart = e.BotRunning && e.SellingNow ? RestartStage.Selling : e.BotRunning ? RestartStage.Quieting : RestartStage.Closing;
        _restartStageAt = DateTime.Now;
        if (_restart == RestartStage.Closing)
        {
            StopBot("Telegram'dan oyun kapatıldı", byUser: true); // a scan or fishing
            CloseGameNow(e);
        }
        string text = "🔴 Oyun kapatılacak: " + (e.BotRunning
            ? "önce satış bitip sakin bir yere çekilecek, bot durdurulacak, sonra oyun kapanacak."
            : "oyun şimdi kapatılıyor.") + " Yeniden açmak için: restart (sadece giriş) ya da başla (giriş + farm).";
        WriteLog(text);
        return text;
    }

    /// <summary>
    /// "restart" / "başla" with the game closed (after "kapat"): started from its launcher (the last game folder),
    /// logged in with the game's own saved details, the last character chosen; the farm started too for "başla".
    /// Null when a game is connected (the usual ways then).
    /// </summary>
    private string? OpenGameCommand(bool work, string why, int? mode = null, string? character = null)
    {
        if (_engine != null)
            return null;
        _ipBack = null; // opened now: the old address no longer waited for
        if (!_profile.AutoLogin)
            return "Oyun kapalı ve otomatik giriş kapalı; oyun açılamıyor (ayarlardan açılabilir).";
        string? folder = _gameFolder ?? (_profile.LastGameFolder.Length > 0 ? _profile.LastGameFolder : null);
        if (folder == null || !File.Exists(Path.Combine(folder, "Mobile2Launcher.exe")))
            return "Oyun kapalı ve oyunun klasörü bilinmiyor; oyunu bir kez elle aç.";
        if (_resume != null && _gameGoneAt != DateTime.MinValue)
            return "Oyun zaten açılıyor.";
        if (string.IsNullOrEmpty(character))
            character = NextCharacter();
        if (character.Length == 0 && _accounts.Current == null)
            return "Oyun kapalı ve hangi karakterle girileceği bilinmiyor; oyunu bir kez elle aç.";
        int workMode = mode ?? _mode;
        _gameFolder = folder;
        _resume = new ResumeWork(character, workMode, DateTime.Now, work, why);
        _wrongCharTold = _selectStuckTold = false;
        _pickTries = 0;
        _launches = 0;
        _gameGoneAt = DateTime.Now - RestartAfter; // the launcher at once
        string text = $"🟢 Oyun açılıyor: {Called(character)} ile girilecek" + (work ? $", sonra {ModeName(workMode)} başlayacak." : " (bot başlatılmayacak).");
        WriteLog(text);
        return text;
    }

    /// <summary>Asked to close for good ("kapat"): nothing noted to go back to, the game asked to close.</summary>
    private void CloseGameNow(BotEngine e)
    {
        _restart = RestartStage.Closing;
        _restartStageAt = DateTime.Now;
        _resume = null;
        e.KickedWhileWorking = false; // not "thrown out": not logged in again
        _closingPid = 0;
        try
        {
            using var game = Process.GetProcessById((int)e.Window.ProcessId);
            game.CloseMainWindow();
            WriteLog("🔴 Oyun Telegram'dan kapatılıyor.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    private SekoBot.Native.ConnectionWatch? _link;

    /// <summary>The game closed for a changed address: the old one waited for, then the game opened and the work gone on with.</summary>
    private SekoBot.Native.AddressReturn? _ipBack;
    private (int Mode, bool Work, string Character, uint Pid) _ipBackWork;

    /// <summary>The old address stays this long before the game is opened again.</summary>
    internal static readonly TimeSpan IpSteadyFor = TimeSpan.FromMinutes(3);

    /// <summary>
    /// The internet address changed: told; with "IP değişirse oyunu kapat" on and the game in play, the bot stopped and
    /// the game closed at once (no sale trip or quiet spot waited for) and not started again.
    /// </summary>
    private void AddressChanged(string before, string now)
    {
        string text = $"🌐 IP değişti: {before} → {now}.";
        if (_ipBack is { } back && _engine == null)
        {
            WriteLog(text + (now == back.ClosedOn
                ? $" Eski IP geri geldi; {IpSteadyFor.TotalMinutes:0} dk böyle kalırsa oyun yeniden açılacak."
                : $" Eski IP'nin ({back.ClosedOn}) geri gelmesi bekleniyor."));
            return;
        }
        bool inGame = _engine is { } e && e.World is { } w && w.MapName.Length > 0 && !BotEngine.IsLoginScreen(w.MapName) && !w.MapName.StartsWith('_');
        if (!_profile.QuitOnIpChange || !inGame || _engine is not { } game || _closeOnly)
        {
            WriteLog(text);
            return;
        }
        if (_restart != RestartStage.None)
            _restart = RestartStage.None; // a restart going on: closed for good instead
        _closeOnly = true;
        _restartWork = false;
        _restartPid = game.Window.ProcessId;
        _closingCharacter = game.CharacterName.Length > 0 ? game.CharacterName : _lastCharacter;
        bool work = game.BotRunning || game.Fishing || game.FishingPaused || game.ScanningMarket;
        int mode = game.Fishing || game.FishingPaused ? FishingMode : game.ScanningMarket ? MarketMode : game.BotRunning ? FarmMode : _mode;
        StopBot("IP değişti", byUser: true);
        CloseGameNow(game);
        _ipBack = new SekoBot.Native.AddressReturn(before, IpSteadyFor);
        _ipBackWork = (mode, work, _closingCharacter, game.Window.ProcessId);
        text += " Oyun hemen kapatılıyor (ayar: IP değişirse oyunu kapat)." +
                $" Eski IP ({before}) geri gelip {IpSteadyFor.TotalMinutes:0} dk sabit kalırsa oyun kendisi açılacak" +
                (work ? $" ve {ModeName(mode)} devam edecek." : " (bot çalışmıyordu; başlatılmayacak).") +
                " Beklemeden açmak için: restart ya da başla; beklemeyi iptal için: dur.";
        WriteLog("🔴 " + text);
        TellTelegram("🔴 " + text);
    }

    /// <summary>
    /// Every 2 s with the game closed for a changed address: the old address back and steady → the game opened from its
    /// launcher, the same character, the work it was doing. A game opened meanwhile (by hand) ends the wait.
    /// </summary>
    private void IpBackTick()
    {
        if (_ipBack is not { } back)
            return;
        if (_engine is { } e)
        {
            if (e.Window.ProcessId != _ipBackWork.Pid)
            {
                _ipBack = null;
                WriteLog("🌐 Oyun açıldı; eski IP'nin dönmesi artık beklenmiyor.");
            }
            return; // the closed game still going away
        }
        if (_restart != RestartStage.None || _closeOnly || _link is not { } link || !back.Seen(link.PublicIp, DateTime.Now))
            return;
        _ipBack = null;
        var (mode, work, character, _) = _ipBackWork;
        string reply = OpenGameCommand(work, "IP eskiye döndü", mode, character) ?? "Oyun zaten bağlı.";
        string text = $"🌐 Eski IP ({back.ClosedOn}) {IpSteadyFor.TotalMinutes:0} dk sabit kaldı. " + reply;
        WriteLog(text);
        TellTelegram(text);
    }

    /// <summary>
    /// Opened again by the watcher after PARDUS crashed: told (with the error), and the work it was doing noted the way
    /// an update notes it — once its game is connected again and in play, that work goes on.
    /// </summary>
    private void ResumeAfterCrash()
    {
        if (!Watchdog.Restarted)
            return;
        string? error = Watchdog.TakeCrash();
        var work = Watchdog.WorkBefore();
        bool goOn = work is { Running: true, Character.Length: > 0 }
            && SharedFile.Update<Dictionary<string, WorkBeforeUpdate>>(AfterUpdateFile,
                all => all[work.Character] = new WorkBeforeUpdate { Mode = work.Mode, Running = true, At = DateTime.Now }) != null;
        string text = "⚠ PARDUS beklenmedik şekilde kapanmıştı" + (error != null ? $" ({error})" : "") + "; kendisi yeniden açıldı" +
                      (goOn ? $", {work!.Character} ile {ModeName(work.Mode)} devam edecek." : ".");
        WriteLog(text);
        TellTelegram(text);
    }

    /// <summary>A Telegram message from PARDUS itself (the game may be gone: no engine to send it).</summary>
    private void TellTelegram(string text)
    {
        var p = _profile;
        if (!p.TelegramEnabled || string.IsNullOrWhiteSpace(p.TelegramToken) || string.IsNullOrWhiteSpace(p.TelegramChatId))
            return;
        string name = _lastCharacter.Length > 0 ? _lastCharacter : p.LastCharacter;
        Background.Run(async () =>
        {
            if (await SekoBot.Update.TelegramNotifier.SendSurelyAsync(p.TelegramToken, p.TelegramChatId, $"PARDUS · {(name.Length > 0 ? name : Environment.MachineName)}\n{text}",
                    TelegramHub.Under(text, name, TelegramHub.Read(p)), waiting: PostLog) is string error)
                PostLog(error);
        }, "Telegram bildirimi");
    }

    /// <summary>Every 2 s: the restart asked for, step by step (the launcher and the login then go as after an update).</summary>
    private void RestartTick()
    {
        if (_restart == RestartStage.None)
            return;
        var now = DateTime.Now;
        if (_engine is not { } e || e.Window.ProcessId != _restartPid)
        {
            if (_closeOnly)
            {
                // Closed for good: nothing to go back to.
                _closeOnly = false;
                _resume = null;
                _restart = RestartStage.None;
                string closed = $"🔴 Oyun kapatıldı{(_closingCharacter.Length > 0 ? $" ({_closingCharacter})" : "")}. Yeniden açmak için: restart ya da başla.";
                WriteLog(closed);
                TellTelegram(closed);
                return;
            }
            // The game gone (closed): the launcher, the login and the work follow in ResumeTick.
            if (_restart == RestartStage.Closing && _gameGoneAt == DateTime.MinValue)
                _gameGoneAt = now;
            _restart = RestartStage.None;
            return;
        }
        switch (_restart)
        {
            case RestartStage.Selling:
                if (e.BotRunning && e.SellingNow && now - _restartStageAt < SellBeforeUpdate)
                    return;
                _restart = RestartStage.Quieting;
                _restartStageAt = now;
                return;
            case RestartStage.Quieting:
                if (e.BotRunning && !e.QuietFor(_closeOnly ? "🔴 Oyunu kapatma" : "🔄 Oyunu yeniden başlatma") && now - _restartStageAt < QuietBeforeUpdate)
                    return;
                e.QuietFor(null);
                if (_closeOnly)
                {
                    if (e.BotRunning)
                        StopBot("Telegram'dan oyun kapatıldı", byUser: true);
                    CloseGameNow(e);
                    return;
                }
                string character = e.CharacterName.Length > 0 ? e.CharacterName : _lastCharacter;
                if (e.BotRunning)
                    StopBot("oyun yeniden başlatılıyor");
                _restart = RestartStage.Closing;
                _restartStageAt = now;
                CloseForRestart(e, character);
                return;
            case RestartStage.Closing:
                if (now - _restartStageAt > RestartCloseWait)
                {
                    KillGame(_restartPid, _closeOnly ? "Telegram'dan kapatıldı" : "yeniden başlatma için");
                    _restartStageAt = now; // tried again only after another wait
                }
                return;
        }
    }

    /// <summary>
    /// "başla" with the game on its login screen or character select: logged in with the game's own saved details, "Başla"
    /// pressed with the character shown (else the last one played), then the farm started (the user: "uzak bir PC'den
    /// yönetiyorum"). The reply; null when the game is already in play (started the usual way).
    /// </summary>
    private string? EnterGameAndWork(BotEngine e, string why, int mode = FarmMode)
    {
        var world = e.World;
        var select = e.CharSelectNow();
        bool onLogin = world != null && BotEngine.IsLoginScreen(world.MapName);
        if (select == null && !onLogin)
            return null;
        if (!_profile.AutoLogin)
            return "Başlatılamadı: oyun giriş ekranında ve otomatik giriş kapalı (ayarlardan açılabilir).";
        if (Resting)
            return "Oyundan çıkış molası sürüyor; mola bitince kendisi girip devam edecek.";
        // The account chosen in the list: its own character ("": the one the game will show).
        bool other = select == null && _accounts.Current != null;
        string character = select is { Selected.Length: > 0 } s ? s.Selected
            : other ? _accounts.Current!.Character
            : _resume is { } pending ? pending.Character
            : _lastCharacter.Length > 0 ? _lastCharacter : _profile.LastCharacter;
        if (character.Length == 0 && !other)
            return "Başlatılamadı: hangi karakterle girileceği bilinmiyor; karakteri seçip 'Başla'ya bas.";
        _resume = new ResumeWork(character, mode, DateTime.Now, true, why);
        _wrongCharTold = _selectStuckTold = false;
        _pickTries = 0;
        _selectSince = DateTime.MinValue;
        e.KickedWhileWorking = true; // the login button pressed on the login screen
        string text = select != null
            ? $"▶ Karakter seçiminde {character} ile 'Başla'ya basılacak, oyuna girince {ModeName(mode)} başlayacak."
            : $"▶ Oyuna giriş yapılacak, {Called(character)} ile girilip {ModeName(mode)} başlayacak.";
        WriteLog(text);
        return text;
    }

    /// <summary>The work noted (by character) and the game asked to close.</summary>
    private void CloseForRestart(BotEngine e, string character)
    {
        _resume = new ResumeWork(character, _restartMode, DateTime.Now, _restartWork, "Oyun yeniden başlatıldı");
        _wrongCharTold = _selectStuckTold = false;
        _pickTries = 0;
        _closingPid = e.Window.ProcessId;
        e.StopMarketScan(); // nothing more clicked in a game that is closing (it ended by an error, 2026-12-25)
        try
        {
            using var game = Process.GetProcessById((int)e.Window.ProcessId);
            game.CloseMainWindow();
            WriteLog("🔄 Oyun yeniden başlatma için kapatılıyor.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }
}
