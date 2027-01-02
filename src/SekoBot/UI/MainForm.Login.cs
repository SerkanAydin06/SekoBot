using System.Diagnostics;
using SekoBot.Bot;
using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Input;
using SekoBot.Memory;
using SekoBot.Native;
using SekoBot.Recording;
using SekoBot.Update;
using SekoBot.Vision;

namespace SekoBot.UI;

/// <summary>Logging in again after a maintenance: the game made big for the login screen, one SekoBot at a time.</summary>
internal sealed partial class MainForm
{
    // ── Logging in again after a maintenance ──
    private bool _loginSeen, _loginEnlarged;
    private DateTime _nextLoginAt = DateTime.MinValue, _enlargedAt;
    private Rectangle _beforeEnlarged, _grownTo;
    private int _loginTries;

    /// <summary>
    /// Every 2 s: on the login screen the login button is pressed every few minutes (the game's own saved
    /// name and password; the button is cut off in a small window, so the game is made big for the press);
    /// through to the character select: a message, the windows arranged again.
    /// </summary>
    private void LoginTick()
    {
        if (_engine is not { } e || !Win32.IsWindow(e.Window.Handle))
            return;
        // Only for a game kicked out while its bot was working; a bot left standing doesn't log in.
        var s = _profile.AutoLogin && (e.KickedWhileWorking && !Resting || _loginEnlarged) && !e.BotRunning && !e.Fishing && !e.ScanningMarket ? e.LoginNow() : null;
        var now = DateTime.Now;
        // Made big for a try: put back as soon as the try is answered (the button back), at the latest after 30 s —
        // whatever else happens (seen: windows left big).
        if (_loginEnlarged)
        {
            bool answered = _pressedAt > _enlargedAt && now - _pressedAt > TimeSpan.FromSeconds(2.5) && s is { Waiting: false };
            if (s is not { Showing: true } || s.LoggedIn || answered || now - _enlargedAt > TimeSpan.FromSeconds(30))
                PutGameBack(e);
        }
        if (s == null)
            return;
        if (s.LoggedIn)
        {
            e.KickedWhileWorking = false;
            if (_loginSeen)
            {
                _loginSeen = false;
                string text = $"🟢 Sunucu açıldı: giriş yapıldı ({_loginTries} deneme), karakter seçim ekranında.";
                WriteLog(text);
                e.Notify(text);
            }
            return;
        }
        if (!s.Showing)
            return;
        if (_loginSeen && AccountClosedTick(e, _pressedAt, now))
            return;
        if (!_loginSeen)
        {
            _loginSeen = true;
            _loginTries = 0;
            // At once (the user, 2026-12-25: "o ekranı görünce hemen girmesi lazım"; it was 10 s), only the screen let come up
            // whole; several SekoBots on one computer one after the other, not all at the same moment.
            _nextLoginAt = now + TimeSpan.FromSeconds(1.5 + 25 * (Instance.Number - 1));
            WriteLog($"Oyun giriş ekranında. Sunucu açılana kadar her {_profile.AutoLoginMinutes:0.#} dakikada bir giriş denenecek (oyunun kayıtlı bilgileriyle; şifreye dokunulmaz).");
        }
        if (s.Waiting || now < _nextLoginAt || IpTaken("giriş yapılmıyor"))
            return;
        Win32.GetClientRect(e.Window.Handle, out var client);
        bool cut = s.Button is not { } b || b.Bottom > client.Bottom - client.Top || b.Right > client.Right - client.Left || b.Width < 4;
        if (cut)
        {
            if (!_loginEnlarged)
            {
                // The button is under the window's bottom edge (the game doesn't shrink its screens below
                // 480 pixels): the game grown in its place just enough to show the screen whole, for a
                // moment — one SekoBot at a time (seen: two games big at once, the screen a mess).
                if (!TakeLoginTurn())
                    return;
                _beforeEnlarged = WindowLayout.Visible(e.Window.Handle);
                _grownTo = WindowLayout.GrowForUi(e.Window.Handle);
                if (_grownTo.IsEmpty)
                {
                    // Big enough already, still cut off: the whole work area as before.
                    WindowLayout.FillWithGame(e.Window.Handle, BottomBand);
                    _grownTo = WindowLayout.Visible(e.Window.Handle);
                }
                _loginEnlarged = true;
                _enlargedAt = now;
                WindowLayout.TellAllMini();
                return;
            }
            if (now - _enlargedAt < TimeSpan.FromSeconds(15))
                return; // drawing after the resize
            _nextLoginAt = now + TimeSpan.FromMinutes(Math.Max(1, _profile.AutoLoginMinutes));
            WriteLog("Giriş düğmesi görünmüyor; bir sonraki denemede yeniden bakılacak.");
            PutGameBack(e);
            return;
        }
        if (_choosing == null && !AccountWritten(e, now) || !ChannelChosen(e, now))
            return;
        e.PressLogin(s.Button!.Value);
        _loginTries++;
        _pressedAt = now;
        var again = NextLogin(_loginTries, _channelBoxMissing, _profile.AutoLoginMinutes);
        _channelBoxMissing = false;
        _nextLoginAt = now + again;
        if (_loginTries == 1 || _loginTries % 10 == 0)
            WriteLog($"Giriş denendi ({_loginTries}. kez); " + (again < TimeSpan.FromMinutes(1) ? $"ekran tam gelmemişti, girilemezse {again.TotalSeconds:0} saniye sonra yeniden."
                : $"sunucu açılmadıysa {_profile.AutoLoginMinutes:0.#} dakika sonra yeniden."));
    }

    /// <summary>How long after a press the next one comes. Without the channel's box the screen wasn't whole (still drawn, or under the
    /// message of the lost line) and the press did nothing (2027-01-02 14:24, SekoLast: three minutes stood):
    /// soon again, twice at most.</summary>
    internal static TimeSpan NextLogin(int tries, bool boxMissing, double minutes) =>
        boxMissing && tries <= 2 ? TimeSpan.FromSeconds(20) : TimeSpan.FromMinutes(Math.Max(1, minutes));

    private DateTime _pressedAt = DateTime.MinValue;
    private Mutex? _loginTurn;
    private bool _haveLoginTurn;

    /// <summary>Only one SekoBot makes its game big for a login try at a time (a mutex shared by them all).</summary>
    private bool TakeLoginTurn()
    {
        try
        {
            _loginTurn ??= new Mutex(false, @"Local\SekoBot.LoginTry");
            _haveLoginTurn = _loginTurn.WaitOne(0);
        }
        catch (AbandonedMutexException) { _haveLoginTurn = true; } // a SekoBot closed while holding it
        return _haveLoginTurn;
    }

    private void LetGoLoginTurn()
    {
        if (!_haveLoginTurn)
            return;
        _haveLoginTurn = false;
        try { _loginTurn?.ReleaseMutex(); } catch (ApplicationException) { }
    }
}
