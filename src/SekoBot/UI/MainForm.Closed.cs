using SekoBot.Bot;
using SekoBot.Vision;

namespace SekoBot.UI;

/// <summary>"Bu hesap engellendi." after a login try: tried no more, told at once (the user, 2026-12-25).</summary>
internal sealed partial class MainForm
{
    private Task<string>? _closedReading;
    private DateTime _closedLookAt;
    private int _closedSeen, _wrongSeen;

    /// <summary>Looked at from 2 s after a try until 40 s after it; read so twice, the going on is given up. True: it was.</summary>
    private bool AccountClosedTick(BotEngine e, DateTime pressedAt, DateTime now)
    {
        if (_closedReading is { IsCompleted: true } read)
        {
            _closedReading = null;
            // The reader busy: looked at again.
            bool closed = read.IsCompletedSuccessfully && ScreenLoginSays.Closed(read.Result);
            _closedSeen = closed ? _closedSeen + 1 : 0;
            _wrongSeen = _typed != null && read.IsCompletedSuccessfully && ScreenLoginSays.Wrong(read.Result) ? _wrongSeen + 1 : 0;
            if (_wrongSeen >= 2)
            {
                _wrongSeen = 0;
                SignInGivenUp(e, "oyun hesap adını ya da şifreyi kabul etmedi; Hesaplar penceresinden kontrol et");
                return true;
            }
            if (_closedSeen >= 2)
            {
                _closedSeen = 0;
                AccountClosed(e);
                return true;
            }
        }
        var since = now - pressedAt;
        if (since < TimeSpan.FromSeconds(2) || since > TimeSpan.FromSeconds(40))
            _closedSeen = _wrongSeen = 0;
        else if (_closedReading == null && now >= _closedLookAt && e.LoginSays() is { } piece)
        {
            _closedLookAt = now + TimeSpan.FromSeconds(2);
            _closedReading = Task.Run(() => ScreenLoginSays.Read(piece));
        }
        return false;
    }

    private void AccountClosed(BotEngine e)
    {
        string name = _resume?.Character is { Length: > 0 } meant ? meant : e.CharacterName ?? "";
        if (_typed is { } typed && _accounts.Find(typed.Name) is { } account)
        {
            account.Closed = DateTime.Now;
            SaveAccounts();
        }
        _typed = null;
        PutGameBack(e);
        _visionOut = _loginSeen = false;
        if (SkipAccount(e, "oyun \"Bu hesap engellendi.\" diyor"))
            return;
        e.KickedWhileWorking = false;
        CancelGoingOn("hesap engellendi");
        string text = $"⛔ {(name.Length > 0 ? name + ": o" : "O")}yun \"Bu hesap engellendi.\" diyor. Giriş denemesi bırakıldı, bot durdu; hesabı yalnız oyunun yönetimi açabilir.";
        WriteLog(text);
        e.Notify(text);
    }
}
