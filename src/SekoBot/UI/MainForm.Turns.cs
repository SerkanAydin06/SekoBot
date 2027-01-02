using SekoBot.Bot;
using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>
/// The accounts played in turn (the user, 2027-01-01: "3 saat bi hesapla kasacak, sonra başka bi hesapla girip yine 3 saat"):
/// an account's hours of farming over, the game is left the way it is for a break (what attacks is fought first), the next
/// account is logged in with and does its own work (farm, market, fishing) with its own character's settings. Hesaplar window.
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>The account whose turn comes once the game is left; null: no change going on.</summary>
    private string? _turnTo;
    private DateTime _turnTickAt, _turnSavedAt, _turnNotBefore;
    /// <summary>Accounts the game did not let in: left out until the list is changed or PARDUS starts again.</summary>
    private readonly HashSet<string> _turnFailed = [];

    /// <summary>After a logout that didn't work the change is tried again this much later.</summary>
    private static readonly TimeSpan TurnAgainAfter = TimeSpan.FromMinutes(10);

    /// <summary>The list is this computer's, one game's: a second PARDUS here would log the same accounts in. GÖRÜNTÜ can't leave
    /// the game by itself.</summary>
    private bool TakingTurns => _accounts.Rotate && Instance.IsFirst && !Vision;

    /// <summary>Working time counted for the account playing; true when its turn is over and the next one's name is set.</summary>
    private bool TurnOver(BotEngine e, DateTime now)
    {
        if (!TakingTurns || !(e.BotRunning || e.Fishing || e.ScanningMarket) || _accounts.Playing(e.CharacterName ?? "") is not { } playing)
        {
            // Stopped: the time played is on disk at once (an update or a closed PARDUS goes on from there).
            if (_turnTickAt != default)
                SaveAccounts();
            _turnTickAt = default;
            return TakingTurns && WorkOver(e, now);
        }
        WorkOverForget();
        e.ActivityEndedItself = false;
        if (_turnTickAt != default && StillGame.Plays(e.GameStillMsNow))
            playing.PlayedMinutes += Math.Min((now - _turnTickAt).TotalMinutes, 10 / 60.0);
        _turnTickAt = now;
        if (now - _turnSavedAt >= TimeSpan.FromSeconds(15))
        {
            _turnSavedAt = now;
            SaveAccounts();
        }
        if (_updatingAll || now < _turnNotBefore || !playing.TurnDone || !_profile.AutoLogin || _accounts.After(playing.Name, _turnFailed) is not { } next)
            return false;
        _turnTo = next.Name;
        string text = $"🔁 {Called(e.CharacterName ?? "")}: {playing.Hours:0.#} saatlik sırası doldu. Sıradaki hesap: {WithWork(next)}. {(e.BotRunning ? "Önce saldıranlar bitirilip" : "Önce iş durdurulup")} oyundan çıkılacak.";
        WriteLog(text);
        e.Notify(text);
        return true;
    }

    /// <summary>On the login screen: the account <see cref="_turnTo"/> logged in with next, for its own work.</summary>
    private void TakeTurn(BotEngine e)
    {
        if (_turnTo is not { } name || _accounts.Find(name) is not { } next)
        {
            _turnTo = null;
            return;
        }
        _turnTo = null;
        WorkOverForget();
        PinnedCancel(); // a retry of the account before
        int mode = Math.Clamp(next.Work, FarmMode, FishingMode);
        if (mode != _mode && !_inSettings)
            SetMode(mode, save: false);
        _accounts.BeginTurn(next);
        SaveAccounts();
        _signFails = 0;
        _signAgainAt = default;
        _typed = null;
        _writeAnyway = true; // the account before stands in the box
        // Another character's run: its counts are its own.
        e.EndHeldSession("hesap sırası değişti");
        _resume = new ResumeWork(next.Character, mode, DateTime.Now, Why: $"Sıra {InWords(next)} hesabında");
        _wrongCharTold = _selectStuckTold = false;
        _pickTries = 0;
        _selectSince = DateTime.MinValue;
        e.KickedWhileWorking = true; // the login is pressed, then the work begun
        WriteLog($"🔁 Giriş ekranı: şimdi {WithWork(next)} ile girilecek ({next.Hours:0.#} saat).");
    }

    /// <summary>The account couldn't be logged in with: the next one's turn, when there is one. False: none left, or no turns taken.</summary>
    private bool SkipAccount(BotEngine e, string why)
    {
        string failed = _accounts.Chosen;
        if (!TakingTurns || failed.Length == 0 || _resume is not { Work: true })
            return false;
        _turnFailed.Add(failed);
        if (_accounts.After(failed, _turnFailed) is not { } next)
            return false;
        string text = $"⚠ {InWords(_accounts.Current!)} ile girilemedi: {why}. Sıradaki hesaba geçiliyor: {WithWork(next)}.";
        WriteLog(text);
        e.Notify(text);
        _turnTo = next.Name;
        TakeTurn(e);
        return true;
    }

    /// <summary>An account in words: its character, else (never in the game yet) where it stands in the list; the account's name is not told.</summary>
    private string InWords(Account account) => account.Character.Length > 0 ? account.Character : $"{_accounts.Accounts.IndexOf(account) + 1}. hesap";

    /// <summary>The account and what it will do, when that isn't the farm.</summary>
    private string WithWork(Account account) => InWords(account) + (account.Work == FarmMode ? "" : $" ({ModeName(account.Work)})");

    /// <summary>The turns as a tile for the side panel (null: none taken).</summary>
    private StatusSummary.Tile? TurnTile()
    {
        if (!TakingTurns)
            return null;
        if (_turnTo is { } to && _accounts.Find(to) is { } coming)
            return new("HESAP SIRASI", "Değişiyor", $"sıradaki: {WithWork(coming)}", Tone.Amber, Icon: "users");
        if (_accounts.Playing(_engine?.CharacterName ?? "") is not { Hours: > 0 } now)
            return new("HESAP SIRASI", "Bekliyor", "sıradaki bir hesapla oynanmıyor", Icon: "users");
        double left = Math.Max(0, now.Hours * 60 - now.PlayedMinutes);
        string after = _accounts.After(now.Name, _turnFailed) is { } next ? $"sonra {WithWork(next)}" : "sırada başka hesap yok";
        return new("HESAP SIRASI", $"{Duration(TimeSpan.FromMinutes(left))} kaldı", after, Bar: Math.Clamp(now.PlayedMinutes / (now.Hours * 60), 0, 1), Icon: "users");
    }

    /// <summary>The card for the accounts on the page "Güvenlik · Mola".</summary>
    private void AccountRows(Panel page)
    {
        var card = Group(page, "Hesaplar", "swap", 1);
        Toggle turns = null!;
        turns = OnOff(card, "Hesapları sırayla oyna", "Süresi dolan hesaptan çıkılıp sıradakiyle girilir.", () => _accounts.Rotate, v =>
        {
            if (v && !_accounts.CanRotate)
            {
                WriteLog("🔁 Sırayla oynamak için süresi olan en az iki hesap gerekir; Hesaplar penceresinden ekle.");
                turns.Checked = false;
                OpenAccounts();
                return;
            }
            if (v == _accounts.Rotate)
                return;
            try { _accounts.SetRotate(v, _engine?.CharacterName ?? ""); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Trouble.Tell("Hesap listesi yazılamadı", ex); }
            TurnsChanged();
        }, "Her hesap kendi saati kadar, Hesaplar penceresinde seçilen işi yapar (farm, pazar ya da balık). Kalan süre bot durunca, güncellenince ya da bilgisayar kapanınca sıfırlanmaz.");
        Buttons(card, "Hesap listesi", "Ekle, işini ve saatini ver, girilecek hesabı seç.", 120, ("Hesaplar", false, OpenAccounts));
    }

    /// <summary>The list's "Sırayla oyna" was turned on or off.</summary>
    private void TurnsChanged()
    {
        _turnFailed.Clear();
        _turnNotBefore = default;
        ReloadSettings(); // the switch on the page
        if (!_accounts.Rotate || _profile.AutoLogin)
            return;
        // Without it nobody would press the login after the change.
        _profile.AutoLogin = true;
        SaveProfile();
        ReloadSettings();
        WriteLog("🔁 Hesap sırası için \"Kendisi yeniden giriş yapsın\" ayarı da açıldı.");
    }
}
