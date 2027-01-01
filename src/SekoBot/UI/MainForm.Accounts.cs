using SekoBot.Bot;
using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>Logging in with the account the user chose from the list (Güvenlik → Hesaplar).</summary>
internal sealed partial class MainForm
{
    private AccountBook _accounts = AccountBook.Load();
    private Task<(string? Wrong, bool Already)>? _signing;
    /// <summary>Written whatever the box holds: the last try with what stood there failed, or the account was changed in the list.</summary>
    private bool _writeAnyway;
    /// <summary>Written into the login screen now showing: which account, into which game.</summary>
    private (string Name, uint Game)? _typed;
    private string _signingName = "";
    private int _signFails;
    private DateTime _signAgainAt;

    internal const int SignTries = 3;

    /// <summary>Before "Giriş Yap": the chosen account written in. True: the button may be pressed.</summary>
    private bool AccountWritten(BotEngine e, DateTime now)
    {
        if (_signing is { } job)
        {
            if (!job.IsCompleted)
                return false;
            _signing = null;
            var (wrong, already) = job.IsCompletedSuccessfully ? job.Result : ("yazma yarıda kaldı", false);
            if (wrong == null)
            {
                _signFails = 0;
                _writeAnyway = false;
                _typed = (_signingName, e.Window.ProcessId);
                // With its own character, whichever was played before.
                if (_resume is { } resume)
                    _resume = resume with { Character = _accounts.Find(_signingName)?.Character ?? "" };
                if (_accounts.SignedIn != _signingName)
                {
                    _accounts.SignedIn = _signingName;
                    SaveAccounts();
                }
                WriteLog(already ? "🔑 Seçili hesabın adı giriş ekranında zaten yazılı; yeniden yazılmadı." : "🔑 Seçili hesap giriş ekranına yazıldı; 'Giriş Yap'a basılacak.");
                return true;
            }
            _signAgainAt = now + TimeSpan.FromSeconds(10);
            if (++_signFails < SignTries)
                WriteLog($"🔑 Hesap bilgileri yazılamadı ({wrong}); yeniden denenecek.");
            else
                SignInGivenUp(e, $"hesap bilgileri giriş ekranına yazılamadı ({wrong})");
            return false;
        }
        if (_accounts.Current is not { } account || _typed == (account.Name, e.Window.ProcessId))
            return true;
        if (now < _signAgainAt)
            return false;
        string password = Secret.Unprotect(account.Password);
        if (password.Length == 0 && account.Password.Length > 0)
        {
            SignInGivenUp(e, "seçili hesabın şifresi bu Windows kullanıcısında okunamıyor; Hesaplar penceresinde yeniden yaz");
            return false;
        }
        _signingName = account.Name;
        _enlargedAt = now; // not put back small in the middle of the writing
        string[]? others = _writeAnyway ? null : [.. _accounts.Accounts.Select(a => a.Name)];
        _signing = Task.Run(() => e.SignInAsync(account.Name, password, others));
        // Pressed as soon as it is written, not on the next look 2 s later.
        _ = _signing.ContinueWith(_ =>
        {
            try { BeginInvoke(() => Background.Step("Oyuna yeniden giriş", Vision ? VisionLoginTick : LoginTick)); }
            catch (InvalidOperationException) { } // closing
        }, TaskScheduler.Default);
        return false;
    }

    /// <summary>The character to start with: the chosen account's own ("": the one the game will show), else the last one played.</summary>
    private string NextCharacter() => _accounts.Current is { } account ? account.Character : _lastCharacter.Length > 0 ? _lastCharacter : _profile.LastCharacter;

    private static string Called(string character) => character.Length > 0 ? character : "seçili hesabın karakteri";

    private void SignInGivenUp(BotEngine e, string why)
    {
        if (_accounts.SignedIn.Length > 0)
        {
            _accounts.SignedIn = "";
            SaveAccounts();
        }
        _signFails = 0;
        _typed = null;
        _writeAnyway = true;
        PutGameBack(e);
        _visionOut = _loginSeen = false;
        if (SkipAccount(e, why))
            return;
        e.KickedWhileWorking = false;
        CancelGoingOn(why);
        string text = $"⚠ Giriş yapılamadı: {why}. Giriş denemesi bırakıldı.";
        WriteLog(text);
        e.Notify(text);
    }

    /// <summary>Logging in by hand: the listed account whose name was last seen in the login screen's box ("": none).</summary>
    private string _boxName = "";
    private Task<string?>? _boxRead;
    private DateTime _boxAt;
    private static readonly TimeSpan BoxEvery = TimeSpan.FromSeconds(3);

    private void ReadBox(BotEngine e)
    {
        if (_boxRead is { IsCompleted: true } read)
        {
            _boxName = read.IsCompletedSuccessfully ? read.Result ?? "" : "";
            _boxRead = null;
        }
        if (_boxRead != null || _accounts.Accounts.Count == 0 || DateTime.Now - _boxAt < BoxEvery)
            return;
        _boxAt = DateTime.Now;
        string[] names = [.. _accounts.Accounts.Select(a => a.Name)];
        _boxRead = Task.Run(() => e.AccountInBoxAsync(names));
    }

    /// <summary>Every look: the character noted with its account; a login by hand is known by the name in the box.</summary>
    private void AccountTick(BotEngine e, bool inGame, bool onLogin)
    {
        if (onLogin && _signing == null && _accounts.SignedIn.Length == 0)
            ReadBox(e);
        if (inGame && e.CharacterName.Length > 0)
        {
            _typed = null;
            if (_boxName.Length > 0 && _accounts.SignedIn.Length == 0)
                _accounts.SignedIn = _boxName;
            _boxName = "";
            // While the one meant is waited for, the name read may still be the character's before: not this account's.
            if (_resume is { Character.Length: > 0 } meant && meant.Character != e.CharacterName)
                return;
            try { _accounts.Entered(e.CharacterName); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Trouble.Tell("Hesap listesi yazılamadı", ex); }
        }
        else if (onLogin && _typed == null && _signing == null && _accounts.SignedIn.Length > 0 && _resume == null && !e.KickedWhileWorking)
        {
            _accounts.SignedIn = "";
            SaveAccounts();
        }
    }

    private void SaveAccounts()
    {
        try { _accounts.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Trouble.Tell("Hesap listesi yazılamadı", ex); }
    }

    private void OpenAccounts() => AccountsForm.Open(this, _accounts, () =>
    {
        _signFails = 0;
        _signAgainAt = default;
        _typed = null; // the password may be a new one
        _writeAnyway = true;
        TurnsChanged();
    }, () => _engine?.CharacterName ?? "");
}
