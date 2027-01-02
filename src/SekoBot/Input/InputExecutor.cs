using System.Runtime.InteropServices;
using System.Threading.Channels;
using SekoBot.Bot;
using SekoBot.Capture;
using SekoBot.Native;

namespace SekoBot.Input;

/// <summary>
/// Executes bot actions one after another on a background task.
/// Normally input goes through SendInput and only while the game window is in the
/// foreground. In background mode (experimental) keys and clicks are posted to the game
/// window as messages instead, so the game can stay behind other windows; held keys are
/// re-posted with the repeat flag like a real keyboard does. In dry-run mode actions are
/// only logged.
/// </summary>
internal sealed class InputExecutor : IDisposable
{
    private readonly WindowInfo _window;
    private readonly Action<string> _log;
    // Keep releases in FIFO order with their presses, even when the normal input budget is full.
    private const int NormalCapacity = 32;
    private int _queuedNormal;
    private readonly Channel<(BotAction? Action, CancellationToken Token, CancellationTokenSource? Ended)> _queue = Channel.CreateUnbounded<(BotAction?, CancellationToken, CancellationTokenSource?)>(
        new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _cts = new();
    private readonly object _generationGate = new();
    private CancellationTokenSource? _generation;
    private bool _disposed;
    private readonly HashSet<Keys> _held = [];
    private readonly Random _random = new();
    private readonly Task _worker;
    private readonly Func<bool?> _hasTarget;
    private readonly Action<Point> _missed;
    private readonly Action<Point> _selected;
    private readonly Func<double?> _targetHp;
    private bool _warnedFocus, _learnedLogged;
    private DateTime _heldBackAt = DateTime.MinValue;

    /// <summary>Keys held back lately (the game not in front): the character stood still for that, not stuck.</summary>
    public bool HeldBackLately => DateTime.UtcNow - _heldBackAt < TimeSpan.FromSeconds(4);

    /// <summary>
    /// Paused by the user (obstacles edited on the map; the user: "çalışınca da mouse ile oynuyo bot"): no key, click
    /// or move goes to the game, the held keys let go; the screen is still read (the map stays live).
    /// </summary>
    /// <summary>
    /// The game brought back to the front whenever something else comes forward while the bot plays (the user: "bot
    /// otomatik sürekli ön plana alsın"); not over PARDUS's own windows (its settings, its map), not while paused.
    /// </summary>
    public bool KeepFront { get; set; }
    private DateTime _frontTriedAt, _frontToldAt, _frontFailToldAt;
    private static readonly TimeSpan OwnWindowIdle = TimeSpan.FromSeconds(15);

    /// <summary>The game put in front again (<see cref="KeepFront"/>): true when it now is.</summary>
    private bool FrontAgain()
    {
        // With Interception too (it was left out there: the game stayed behind, the pickup key never reached it and
        // the items were left as "someone else's"; the user: "z ye basmıyor gibi, ben basıyorum alınıyor").
        if (!KeepFront || _paused || !Win32.IsWindow(_window.Handle))
            return false;
        nint front = Win32.GetForegroundWindow();
        // PARDUS's own window in front: left while it is being used; nobody at it a while (seen: in front after an
        // update's restart, the bot waiting): the game brought forward too.
        if (front != 0 && Win32.GetWindowThreadProcessId(front, out uint pid) != 0 && pid == (uint)Environment.ProcessId
            && Win32.Idle() < OwnWindowIdle)
            return false;
        var now = DateTime.UtcNow;
        if (now - _frontTriedAt < TimeSpan.FromSeconds(1))
            return false;
        _frontTriedAt = now;
        if (!BringGameToFront())
        {
            // Told what holds the front (to see why: another program refusing, PARDUS's own window…).
            if (now - _frontFailToldAt >= TimeSpan.FromMinutes(5))
            {
                _frontFailToldAt = now;
                string who = "bilinmiyor";
                try
                {
                    if (front != 0 && Win32.GetWindowThreadProcessId(front, out uint frontPid) != 0)
                    {
                        using var program = System.Diagnostics.Process.GetProcessById((int)frontPid);
                        who = program.ProcessName;
                    }
                }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
                _log($"Oyun penceresi öne alınamadı (öndeki program: {who}); tekrar denenecek.");
            }
            return false;
        }
        if (now - _frontToldAt >= TimeSpan.FromMinutes(5))
        {
            _frontToldAt = now;
            _log("Oyun penceresi arkada kalmıştı; öne alındı, devam ediliyor.");
        }
        return true;
    }

    public bool Paused
    {
        get => _paused;
        set
        {
            _paused = value;
            if (value)
                _pausedNew = true;
        }
    }

    private volatile bool _paused, _pausedNew;
    private readonly bool _driverMode;
    private IInputDriver? _driver;
    private string? _driverError;
    private DateTime _nextDriverProbe;
    private readonly bool _background;
    internal bool UsesInterception => _driverMode;
    private readonly Task? _repeater;

    /// <param name="hasTarget">Whether a mob is selected (from memory); null when it can't be told.</param>
    /// <param name="missed">Called with a candidate that was clicked but selected nothing.</param>
    /// <param name="selected">Called with the spot whose click selected a mob.</param>
    /// <param name="background">Post messages to the game window instead of SendInput (experimental).</param>
    public InputExecutor(WindowInfo window, bool dryRun, Action<string> log, Func<bool?> hasTarget,
        Func<double?> targetHp, Action<Point> missed, Action<Point> selected, bool background = false, bool verifyDriver = false)
    {
        _driverMode = InputDriver.Enabled && !dryRun;
        _background = background && !dryRun;
        _targetHp = targetHp;
        _selected = selected;
        _window = window;
        DryRun = dryRun;
        _log = log;
        _hasTarget = hasTarget;
        _missed = missed;
        if (_driverMode && verifyDriver) _driver = InputDriver.Open();
        _generation = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        _worker = Task.Run(RunAsync);
        if (_background || _driverMode)
            _repeater = Task.Run(RepeatHeldKeysAsync);
    }

    public bool DryRun { get; }
    private string? _fatalError;
    internal CancellationToken Lifetime => _cts.Token;
    internal string? FatalError => Volatile.Read(ref _fatalError);

    private void Fail(Exception error)
    {
        if (Interlocked.CompareExchange(ref _fatalError, error.Message, null) == null)
            _log("Girdi hatası: " + error.Message);
        _cts.Cancel();
    }

    public void Enqueue(BotAction action)
    {
        lock (_generationGate)
        {
            if (_generation != null && !_disposed)
            {
                bool normal = action is not KeyUpAction;
                bool accepted = !normal || Interlocked.Increment(ref _queuedNormal) <= NormalCapacity;
                if (accepted && _queue.Writer.TryWrite((action, _generation.Token, null))) return;
                if (normal) Interlocked.Decrement(ref _queuedNormal);
            }
        }
        action.Completion?.TrySetResult(false);
    }

    internal void SuspendInput()
    {
        lock (_generationGate)
        {
            if (_generation == null || _disposed) return;
            var ended = _generation;
            _generation = null;
            ended.Cancel();
            if (!_queue.Writer.TryWrite((null, default, ended))) ended.Dispose();
        }
    }

    internal void ResumeInput()
    {
        lock (_generationGate)
            if (!_disposed) _generation ??= CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
    }

    private volatile bool _holdFront;
    private IDisposable? _jobGuard;
    /// <summary>The mouse is never held longer than this for one job.</summary>
    internal static readonly TimeSpan JobMouseHold = TimeSpan.FromMinutes(5);
    private nint _heldBefore;
    /// <summary>Where the user's cursor was when a job (<see cref="HoldFront"/>) took the mouse: put back once, at the
    /// job's end — not after every click (the user: "arada tekrar mouse benim eski konumuma dönüp tekrar devam ediyor").</summary>
    private Point? _jobCursor;
    private readonly object _cursorGate = new();

    /// <summary>Where the cursor goes back to after a click or drag, and whether a job holds it (then not after each one).</summary>
    private (Point Back, bool Held) CursorBefore()
    {
        Win32.GetCursorPos(out var p);
        var now = new Point(p.X, p.Y);
        if (!_holdFront)
            return (now, false);
        lock (_cursorGate)
            return (_jobCursor ??= now, true);
    }

    /// <summary>After a click or drag: the cursor back where the user had it — at once, or at the job's end.</summary>
    private void CursorBack((Point Back, bool Held) before)
    {
        if (_driverMode || (before.Held && _holdFront))
            return; // the job goes on: the cursor stays with it
        Win32.SetCursorPos(before.Back.X, before.Back.Y);
    }

    /// <summary>The job is over: the cursor where the user had it before the job.</summary>
    private void JobCursorBack()
    {
        Point? back;
        lock (_cursorGate)
            (back, _jobCursor) = (_jobCursor, null);
        if (!_driverMode && back is { } p)
            Win32.SetCursorPos(p.X, p.Y);
    }

    /// <summary>
    /// Several clicks in a row (throwing items away): the game is brought to the front once and
    /// stays there until this is set back to false; only then is the window that was in front put
    /// back (seen: the window flipped front and back for every click, slow and odd).
    /// </summary>
    public bool HoldFront
    {
        get => _holdFront;
        set
        {
            if (_holdFront == value)
                return;
            _holdFront = value;
            // Other SekoBots' market scans wait while this job goes on.
            if (value)
                MouseUse.Begin();
            else
                MouseUse.End();
            // The user's mouse stays held for the whole job, not freed between the clicks.
            if (value && !_driverMode)
                Interlocked.Exchange(ref _jobGuard, MouseGuard.Hold(JobMouseHold))?.Dispose();
            else
                Interlocked.Exchange(ref _jobGuard, null)?.Dispose();
            // The game kept in front for the whole job: brought back at once when something else comes forward
            // (seen: dropped behind in the middle of a job, the clicks then went in from the back and mixed up).
            if (value && !_driverMode)
                Background.Forget(KeepInFrontAsync(), "Oyun penceresini önde tutma");
            if (!value)
            {
                JobCursorBack();
                nint before = Interlocked.Exchange(ref _heldBefore, 0);
                if (before != 0 && Win32.GetForegroundWindow() == _window.Handle)
                    Win32.SetForegroundWindow(before);
            }
        }
    }

    private async Task KeepInFrontAsync()
    {
        while (_holdFront && !_cts.IsCancellationRequested)
        {
            try { await Task.Delay(300, _cts.Token); }
            catch (OperationCanceledException) { return; }
            if (!_holdFront || !Win32.IsWindow(_window.Handle))
                return;
            nint front = Win32.GetForegroundWindow();
            if (front == _window.Handle)
                continue;
            Interlocked.CompareExchange(ref _heldBefore, front, 0);
            BringGameToFront();
        }
    }

    /// <summary>
    /// The game in front for a click. Held in front for a job: tried a few times — never clicked from the back then
    /// (the click would land wherever the game happens to be behind).
    /// </summary>
    private async Task<bool> FrontForClickAsync(nint before, CancellationToken token)
    {
        if (before == _window.Handle || BringGameToFront())
            return true;
        if (!_holdFront)
            return false;
        for (int i = 0; i < 4; i++)
        {
            await Task.Delay(250, token);
            if (BringGameToFront())
                return true;
        }
        return false;
    }

    /// <summary>After an action with the game brought to the front: the window that was in front
    /// goes back, unless the game is held in front (then it goes back at the end).</summary>
    private void PutBack(nint before)
    {
        if (before == _window.Handle || before == 0 || Win32.GetForegroundWindow() != _window.Handle)
            return;
        if (_holdFront)
        {
            Interlocked.CompareExchange(ref _heldBefore, before, 0);
            return;
        }
        Win32.SetForegroundWindow(before);
    }

    private async Task RunAsync()
    {
        try
        {
            await foreach (var (action, token, ended) in _queue.Reader.ReadAllAsync(_cts.Token))
            {
                if (action == null)
                {
                    try { ReleaseAll(); }
                    finally { ended?.Dispose(); }
                    continue;
                }
                if (action is not KeyUpAction) Interlocked.Decrement(ref _queuedNormal);
                if (token.IsCancellationRequested) { action.Completion?.TrySetResult(false); continue; }
                if (DryRun)
                {
                    action.Completion?.TrySetResult(false);
                    _log("[Kuru] " + action);
                    continue;
                }
                if (action is KeyUpAction up)
                {
                    // Releasing is always safe and must never be skipped.
                    bool held;
                    lock (_held) held = _held.Contains(up.Key);
                    if (held)
                    {
                        try { SendKey(up.Key, down: false); }
                        catch (InvalidOperationException) when (_driverMode) { ReleaseAll(); }
                    }
                    continue;
                }
                if (_paused)
                {
                    if (_pausedNew)
                    {
                        _pausedNew = false;
                        ReleaseAll();
                    }
                    action.Completion?.TrySetResult(false);
                    _heldBackAt = DateTime.UtcNow;
                    continue;
                }
                if ((!_background || _driverMode) && Win32.GetForegroundWindow() != _window.Handle && !FrontAgain())
                {
                    if (!_warnedFocus)
                    {
                        // Don't leave the attack key pressed in whatever app is in front now.
                        ReleaseAll();
                        _log("Oyun penceresi odakta değil; girdiler bekletiliyor.");
                    }
                    action.Completion?.TrySetResult(false);
                    _warnedFocus = true;
                    _heldBackAt = DateTime.UtcNow;
                    continue;
                }
                _warnedFocus = false;
                try
                {
                    if (_driverMode && _driver == null)
                    {
                        if (DateTime.UtcNow < _nextDriverProbe) continue;
                        _nextDriverProbe = DateTime.UtcNow.AddSeconds(5);
                        _driver = InputDriver.Open();
                        // Back after a failure (the board pulled out and put in again): told, not only its loss.
                        if (_driverError != null)
                            _log($"✅ {InputDriver.Name} yeniden bulundu; tuşlar yine onunla gidiyor.");
                    }
                    await ExecuteAsync(action, token);
                    _driverError = null;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (InvalidOperationException ex) when (_driverMode && ex is not InterceptionSendException)
                {
                    DropDriver();
                    if (_driverError != ex.Message) _log(ex.Message);
                    _driverError = ex.Message;
                }
                finally { action.Completion?.TrySetResult(false); }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Fail(ex);
        }
        finally
        {
            _queue.Writer.TryComplete();
            while (_queue.Reader.TryRead(out var pending))
            {
                pending.Action?.Completion?.TrySetResult(false);
                pending.Ended?.Dispose();
            }
            lock (_held)
            {
                try { ReleaseAll(); }
                catch (InvalidOperationException ex) { Fail(ex); }
                finally { _driver?.Dispose(); _driver = null; _held.Clear(); }
            }
        }
    }

    internal async Task<bool> ClickAndWaitAsync(ClickAction click, CancellationToken token)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool Wanted() => !token.IsCancellationRequested && click.StillWanted?.Invoke() != false;
        Enqueue(click with { StillWanted = Wanted, Completion = done });
        return await done.Task.WaitAsync(token);
    }

    /// <summary>
    /// One real mouse for every SekoBot on this computer: what moves the real cursor or brings a
    /// game to the front (UI buttons, stalls, dragging items, typing) waits its turn, so two bots
    /// (one scanning the market, one throwing items away) never pull the cursor from each other.
    /// A turn not given back (a bot closed in the middle) is waited for at most 15 s.
    /// </summary>
    private static readonly Semaphore MouseTurn = new(1, 1, @"Local\SekoBot.Mouse");
    /// <summary>Set by a bot with a short, urgent job (a UI button, throwing items) while it waits for
    /// the mouse: a long job (the market scan) lets it go first.</summary>
    private static readonly EventWaitHandle MouseWanted = new(false, EventResetMode.ManualReset, @"Local\SekoBot.MouseWanted");

    internal const int MouseTurnWaitMs = 15_000;
    /// <summary>A long job gives way this long at most (then takes its turn anyway).</summary>
    internal const int MouseYieldMs = 10_000;

    private static bool NeedsMouse(BotAction action) => action is ClickAction { Slow: true } or MouseDragAction or TypeTextAction;

    private async Task ExecuteAsync(BotAction action, CancellationToken token)
    {
        bool turn = false;
        // A job with the real mouse (not the market scan's own clicks): marked for the other SekoBots.
        bool job = NeedsMouse(action) && action is not ClickAction { Yield: true };
        if (job)
            MouseUse.Begin();
        try
        {
            if (NeedsMouse(action))
            {
                bool yields = action is ClickAction { Yield: true };
                // A long job lets a waiting short one go first.
                for (int waited = 0; yields && waited < MouseYieldMs && MouseWanted.WaitOne(0); waited += 100)
                    await Task.Delay(100, token);
                for (int waited = 0; waited < MouseTurnWaitMs; waited += 50)
                {
                    if (turn = MouseTurn.WaitOne(0))
                        break;
                    if (!yields)
                        MouseWanted.Set();
                    await Task.Delay(50, token);
                }
                if (!turn)
                {
                    _log("Fare sırası alınamadı; işlem atlandı.");
                    return;
                }
            }
            token.ThrowIfCancellationRequested();
            await ExecuteCoreAsync(action, token);
        }
        finally
        {
            if (turn)
                MouseTurn.Release();
            if (job)
            {
                MouseWanted.Reset();
                MouseUse.End();
            }
        }
    }

    /// <summary>The shared mouse turn for a moment's cursor use outside the queue (the market's stall
    /// taps): taken only when free right now. Give it back with <see cref="ReleaseMouseTurn"/>.</summary>
    internal static bool TryTakeMouseTurn() => MouseTurn.WaitOne(0);

    internal static void ReleaseMouseTurn() => MouseTurn.Release();

    private async Task ExecuteCoreAsync(BotAction action, CancellationToken token)
    {
        switch (action)
        {
            case ClickAction { Slow: true } button:
                bool clicked = await ClickButtonAsync(button.Client, token, button.Fast, button.StillWanted, button.Right);
                if (clicked) LastInputs.Note($"{(button.Right ? "sağ tık" : "tık")} {button.Client.X};{button.Client.Y}");
                button.Completion?.TrySetResult(clicked);
                break;
            case ClickAction click:
                bool sent = await ClickAsync(click.Client, 30, 60, token, click.StillWanted, click.Right);
                if (sent) LastInputs.Note($"{(click.Right ? "sağ tık" : "tık")} {click.Client.X};{click.Client.Y}");
                click.Completion?.TrySetResult(sent);
                break;
            case HoverAction hover:
                await HoverAsync(hover.Client, token);
                hover.Completion?.TrySetResult(true);
                break;
            case MouseDragAction drag:
                if (drag.StillWanted?.Invoke() == false) break;
                await DragAsync(drag, token);
                break;
            case TypeTextAction type:
                bool typed = await TypeAsync(type.Text, token, type.ClearFirst, type.StillWanted);
                type.Completion?.TrySetResult(typed);
                break;
            case KeyTapAction tap:
                if (tap.StillWanted?.Invoke() == false) break;
                LastInputs.Note(tap.Key.ToString());
                await PressTime.HoldAsync(down => SendKey(tap.Key, down), PressTime.Tap(), token);
                tap.Completion?.TrySetResult(true);
                break;
            case KeyDownAction keyDown:
                SendKey(keyDown.Key, down: true);
                break;
            case FindTargetAction find:
                await ClickCandidateAsync(find.Candidate, token, find.StillWanted);
                break;
            case KeyHoldAction hold:
                SendKey(hold.Key, down: true);
                try { await Task.Delay(PressTime.Vary(hold.Milliseconds), token); }
                finally { SendKey(hold.Key, down: false); }
                break;
        }
        await Task.Delay(_random.Next(30, 70), token);
    }

    private async Task ClickCandidateAsync(Point spot, CancellationToken token, Func<bool>? stillWanted)
    {
        // A bar that was already showing before the click doesn't prove this click selected anything.
        bool hadTarget = _hasTarget() == true;
        double? before = _targetHp();
        if (BotEngine.WorldClickPoint(spot, _window.Width, _window.Height) is not Point target)
            return;
        if (!await ClickAsync(target, 40, 70, token, stillWanted)) return;

        // When it can't be told whether something got selected, wait a bit longer.
        int wait = _hasTarget() == null ? 1500 : 800;
        for (int waited = 0; waited < wait; waited += 50)
        {
            bool fresh = !hadTarget ||
                (before is double b && _targetHp() is double n && Math.Abs(n - b) > 0.02);
            if (_hasTarget() == true && fresh)
            {
                _selected(spot);
                if (!_learnedLogged)
                {
                    _learnedLogged = true;
                    _log("Mob bulundu ve seçildi ✓");
                }
                return;
            }
            await Task.Delay(50, token);
        }
        // Only a click that left nothing selected at all hit empty ground.
        if (_hasTarget() == false)
            _missed(spot);
    }

    /// <summary>
    /// Clicks a game UI button (e.g. "Burada yeniden başla") the way a person does. The game's UI
    /// ignores clicks posted to a window in the background and clicks that are too quick, so:
    /// bring the game to the front for a moment, move the real cursor onto the button and let it
    /// hover, press with a real mouse event, hold, release, and wait for the game to take it.
    /// Afterwards the cursor and the window that was in front are put back.
    /// </summary>
    private async Task<bool> ClickButtonAsync(Point client, CancellationToken token, bool fast = false, Func<bool>? stillWanted = null, bool right = false)
    {
        if (stillWanted?.Invoke() == false)
            return false;
        using var guard = _driverMode ? null : MouseGuard.Hold(); // the user's mouse held first, then the game brought forward
        await LetGoOfUserButtonsAsync(token);
        var previous = CursorBefore();
        nint before = Win32.GetForegroundWindow();
        bool front = await FrontForClickAsync(before, token);
        if (!front && (_holdFront || _driverMode))
        {
            _log("Oyun penceresi öne getirilemedi; tıklama yapılmadı (arkadan tıklanırsa yanlış yere basabilir).");
            return false;
        }
        if (front && before != _window.Handle)
            await Task.Delay(PressTime.Vary(300), token);
        var screen = WindowService.ClientToScreen(_window, client);
        nint lParam = (nint)((client.Y << 16) | (client.X & 0xFFFF));
        try
        {
            if (_driverMode)
                await ApproachAsync(screen, token);
            else
            {
                // Come in with a few small moves so the button sees the cursor arrive (hover).
                for (int i = 0; i < (fast ? 3 : 5); i++)
                {
                    int d = 8 - i * (fast ? 3 : 2);
                    MoveMouse(new Point(screen.X + d, screen.Y + d / 2));
                    if (!_driverMode) Win32.PostMessage(_window.Handle, Win32.WM_MOUSEMOVE, 0, lParam);
                    await Task.Delay(PressTime.Vary(fast ? 35 : 60), token);
                }
                MoveMouse(screen);
            }
            await Task.Delay(PressTime.Vary(fast ? 120 : 300), token);
            if (stillWanted?.Invoke() == false || (front && !AtClickTarget(client, screen)))
                return false; // gone while coming in: no press
            // A right click (buying in an NPC's shop) or the usual left one.
            void PressButton(bool down)
            {
                if (front)
                {
                    var flags = right
                        ? (down ? Win32.MOUSEEVENTF_RIGHTDOWN : Win32.MOUSEEVENTF_RIGHTUP)
                        : (down ? Win32.MOUSEEVENTF_LEFTDOWN : Win32.MOUSEEVENTF_LEFTUP);
                    SendMouse(flags);
                }
                else
                {
                    var message = right
                        ? (down ? Win32.WM_RBUTTONDOWN : Win32.WM_RBUTTONUP)
                        : (down ? Win32.WM_LBUTTONDOWN : Win32.WM_LBUTTONUP);
                    Win32.PostMessage(_window.Handle, message, down ? (right ? Win32.MK_RBUTTON : Win32.MK_LBUTTON) : 0, lParam);
                }
            }
            await PressTime.HoldAsync(PressButton, PressTime.Button(fast), token);
            await Task.Delay(PressTime.Vary(fast ? 200 : 500), token); // keep the cursor there while the game handles it
        }
        finally
        {
            CursorBack(previous);
            if (front)
                PutBack(before);
        }
        if (!front)
            _log("Oyun penceresi öne getirilemedi; tıklama arka plandan gönderildi.");
        return true;
    }

    /// <summary>
    /// Drags like a person: the game in front, the real cursor onto the item, a moment of hover,
    /// press, move over in small steps (the game only starts a drag after the cursor moved a bit
    /// with the button down), let go there. The cursor and the window in front are put back.
    /// </summary>
    private async Task DragAsync(MouseDragAction drag, CancellationToken token)
    {
        var from = drag.From;
        Point? Destination() => drag.LiveDestination == null ? drag.To : drag.LiveDestination();
        using var guard = _driverMode ? null : MouseGuard.Hold(); // the user's mouse can't mix in meanwhile
        var previous = CursorBefore();
        nint before = Win32.GetForegroundWindow();
        bool front = before == _window.Handle || BringGameToFront();
        if (!front)
        {
            _log("Oyun penceresi öne getirilemedi; eşya sürüklenemedi.");
            return;
        }
        if (before != _window.Handle)
            await Task.Delay(PressTime.Vary(300), token);
        var start = WindowService.ClientToScreen(_window, from);
        bool SourceValid() => drag.StillWanted?.Invoke() != false && Win32.GetForegroundWindow() == _window.Handle;
        bool down = false;
        try
        {
            if (_driverMode)
                await ApproachAsync(start, token);
            else
            {
                for (int i = 0; i < 4; i++)
                {
                    MoveMouse(new Point(start.X + 6 - i * 2, start.Y + 3 - i));
                    await Task.Delay(PressTime.Vary(50), token);
                }
                MoveMouse(start);
            }
            await Task.Delay(PressTime.Vary(250), token);
            if (!SourceValid() || !AtClickTarget(from, start) || Destination() == null) return;
            SendMouse(Win32.MOUSEEVENTF_LEFTDOWN);
            down = true;
            await Task.Delay(PressTime.Vary(200), token);
            if (!SourceValid() || Destination() is not Point to
                || WindowService.ClientToScreen(_window, from) != start) return;
            var end = WindowService.ClientToScreen(_window, to);
            bool WindowUnchanged() => Win32.GetForegroundWindow() == _window.Handle
                && WindowService.ClientToScreen(_window, from) == start;
            if (_driverMode)
            {
                if (!await ApproachAsync(end, token, WindowUnchanged)) return;
            }
            else
            {
                const int steps = 20;
                for (int i = 1; i <= steps; i++)
                {
                    if (!WindowUnchanged()) return;
                    MoveMouse(new Point(start.X + (end.X - start.X) * i / steps, start.Y + (end.Y - start.Y) * i / steps));
                    await Task.Delay(PressTime.Vary(25), token);
                }
            }
            await Task.Delay(PressTime.Vary(250), token);
            if (!SourceValid() || Destination() != to || !AtClickTarget(to, end)) return;
            SendMouse(Win32.MOUSEEVENTF_LEFTUP);
            down = false;
            await Task.Delay(PressTime.Vary(400), token);
        }
        finally
        {
            if (down)
            {
                try
                {
                    var origin = WindowService.ClientToScreen(_window, from);
                    if (SourceValid() && TouchTap.Shows(_window, origin))
                    {
                        if (!_driverMode) MoveMouse(origin);
                        else if (!token.IsCancellationRequested)
                            await ApproachAsync(origin, token, SourceValid);
                    }
                }
                finally { SendMouse(Win32.MOUSEEVENTF_LEFTUP); }
            }
            CursorBack(previous);
            PutBack(before);
        }
    }

    /// <summary>
    /// Types text the way a keyboard does, one letter at a time (Unicode input, so Turkish letters
    /// work), with the game in front. The window that was in front is put back afterwards.
    /// </summary>
    /// <summary>One virtual key down or up, as a real keyboard event (the game in front).</summary>
    private void VirtualKey(ushort vk, bool down)
    {
        if (_driverMode) { SendKey((Keys)vk, down); return; }
        var input = new Win32.INPUT { type = Win32.INPUT_KEYBOARD };
        input.u.ki.wVk = vk;
        input.u.ki.dwFlags = down ? 0u : Win32.KEYEVENTF_KEYUP;
        SendTypingInput(input);
    }

    private static void SendTypingInput(Win32.INPUT input)
    {
        if (Win32.SendInput(1, [input], Marshal.SizeOf<Win32.INPUT>()) != 1)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }

    private async Task<bool> TypeAsync(string text, CancellationToken token, bool clearFirst, Func<bool>? stillWanted)
    {
        nint before = Win32.GetForegroundWindow();
        bool front = before == _window.Handle || BringGameToFront();
        if (!front)
        {
            _log("Oyun penceresi öne getirilemedi; mesaj yazılamadı.");
            return false;
        }
        if (before != _window.Handle)
            await Task.Delay(PressTime.Vary(300), token);
        bool CanType() => !token.IsCancellationRequested && stillWanted?.Invoke() != false && Win32.GetForegroundWindow() == _window.Handle;
        try
        {
            if (!CanType()) return false;
            nint layout = _driverMode ? InterceptionKeyboard.Layout(_window.Handle) : 0;
            short[]? chords = _driverMode ? text.Select(c => InterceptionKeyboard.Character(c, layout)).ToArray() : null;
            if (chords?.Any(v => v < 0 || (v >> 8) > 7) == true)
                throw new InvalidOperationException("Metin etkin klavye düzeniyle yazılamıyor.");
            if (clearFirst)
            {
                // Empty the box first: Ctrl+A selects what is in it, Backspace removes it.
                VirtualKey(0x11, true);
                try { await PressTime.HoldAsync(down => VirtualKey(0x41, down), PressTime.Tap(), token); }
                finally { VirtualKey(0x11, false); }
                await Task.Delay(PressTime.Vary(60), token);
                if (!CanType()) return false;
                await PressTime.HoldAsync(down => VirtualKey(0x08, down), PressTime.Tap(), token);
                await Task.Delay(PressTime.Vary(80), token);
            }
            if (chords != null)
            {
                for (int i = 0; i < chords.Length; i++)
                {
                    if (!CanType()) return false;
                    int mods = chords[i] >> 8;
                    if (char.IsLetter(text[i]) && Control.IsKeyLocked(Keys.CapsLock)) mods ^= 1;
                    var pressed = new Stack<Keys>();
                    try
                    {
                        foreach (var (mask, key) in new[] { (1, Keys.ShiftKey), (2, Keys.ControlKey), (4, Keys.Menu) })
                            if ((mods & mask) != 0)
                            {
                                SendKey(key, true);
                                pressed.Push(key);
                            }
                        await PressTime.HoldAsync(down => SendKey((Keys)(chords[i] & 255), down), PressTime.CharacterHold(), token);
                    }
                    finally { while (pressed.TryPop(out var key)) SendKey(key, false); }
                    await Task.Delay(PressTime.CharacterGap(text[i]), token);
                }
                return CanType();
            }
            foreach (char c in text)
            {
                if (!CanType()) return false;
                var down = new Win32.INPUT { type = Win32.INPUT_KEYBOARD };
                down.u.ki.wScan = c;
                down.u.ki.dwFlags = Win32.KEYEVENTF_UNICODE;
                var up = down;
                up.u.ki.dwFlags = Win32.KEYEVENTF_UNICODE | Win32.KEYEVENTF_KEYUP;
                await PressTime.HoldAsync(pressed => SendTypingInput(pressed ? down : up),
                    PressTime.CharacterHold(), token);
                await Task.Delay(PressTime.CharacterGap(c), token);
            }
            return CanType();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            _log("Metin girdisi gönderilemedi: " + ex.Message);
            return false;
        }
        finally
        {
            if (before != _window.Handle && before != 0 && Win32.GetForegroundWindow() == _window.Handle)
                Win32.SetForegroundWindow(before);
        }
    }

    /// <summary>
    /// A mouse button the user still has down when the game comes forward would press inside the game (seen: things
    /// clicked by mistake): waited until let go (at most a second; the guard keeps new presses out meanwhile).
    /// </summary>
    private static async Task LetGoOfUserButtonsAsync(CancellationToken token)
    {
        for (int i = 0; i < 10 && ((Win32.GetAsyncKeyState(0x01) & 0x8000) != 0 || (Win32.GetAsyncKeyState(0x02) & 0x8000) != 0); i++)
            await Task.Delay(100, token);
    }

    /// <summary>Puts the game window in front. Windows only lets a program do that right after
    /// a key event, hence the Alt tap first.</summary>
    private bool BringGameToFront()
    {
        // One at a time: a job's watch and its click did it at once, and the second one's Alt went into the game the first
        // had just brought forward (its menu opened and it stood still, see MenuMode).
        lock (FrontGate)
            return BringGameToFrontLocked();
    }

    private static readonly object FrontGate = new();

    private bool BringGameToFrontLocked()
    {
        if (Win32.GetForegroundWindow() == _window.Handle)
            return true;
        if (_driverMode)
        {
            // The Alt tap through the driver too (nothing goes past Interception).
            try
            {
                if (_driver != null)
                {
                    nint layout = InterceptionKeyboard.Layout(_window.Handle);
                    _driver.Send(Keys.Menu, true, layout);
                    _driver.Send(Keys.Menu, false, layout);
                }
            }
            catch (InvalidOperationException) { }
        }
        else
            MenuMode.TapAlt();
        Win32.SetForegroundWindow(_window.Handle);
        if (Win32.GetForegroundWindow() == _window.Handle)
            return true;
        // Refused (another SekoBot just put its game in front, or a window holds the focus): share the
        // input of the window in front for a moment; then Windows lets the game come forward.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            nint front = Win32.GetForegroundWindow();
            uint frontThread = front != 0 ? Win32.GetWindowThreadProcessId(front, out _) : 0;
            uint me = Win32.GetCurrentThreadId();
            bool attached = frontThread != 0 && frontThread != me && Win32.AttachThreadInput(me, frontThread, true);
            try
            {
                Win32.BringWindowToTop(_window.Handle);
                Win32.SetForegroundWindow(_window.Handle);
            }
            finally
            {
                if (attached)
                    Win32.AttachThreadInput(me, frontThread, false);
            }
            if (Win32.GetForegroundWindow() == _window.Handle)
                return true;
            Thread.Sleep(120);
        }
        // (With a driver or the USB board every click goes through it.)
        if (_driverMode || CaptionClick.Try(_window.Handle, _log) is not { } came)
            return false;
        _log(came ? "Oyun penceresi başlık çubuğuna tıklanarak öne getirildi (öndeki program klavyeyi tutuyordu)."
            : "Oyun penceresi başlık çubuğuna tıklanarak da öne getirilemedi.");
        return came;
    }

    /// <summary>Left click at a point of the game's client area.</summary>

    private async Task<bool> ClickAsync(Point client, int settleMin, int settleMax, CancellationToken token, Func<bool>? stillWanted = null, bool right = false)
    {
        if (stillWanted?.Invoke() == false) return false;
        if (_background && !_driverMode)
        {
            // Client coordinates in lParam; the real cursor is left alone.
            nint lParam = (nint)((client.Y << 16) | (client.X & 0xFFFF));
            Win32.PostMessage(_window.Handle, Win32.WM_MOUSEMOVE, 0, lParam);
            await Task.Delay(_random.Next(settleMin, settleMax), token);
            if (stillWanted?.Invoke() == false) return false;
            await PressTime.HoldAsync(down => Win32.PostMessage(_window.Handle,
                right ? (down ? Win32.WM_RBUTTONDOWN : Win32.WM_RBUTTONUP) : (down ? Win32.WM_LBUTTONDOWN : Win32.WM_LBUTTONUP), down ? (right ? Win32.MK_RBUTTON : Win32.MK_LBUTTON) : 0, lParam),
                PressTime.Tap(), token);
            return true;
        }
        using var guard = _driverMode ? null : MouseGuard.Hold();
        var screen = WindowService.ClientToScreen(_window, client);
        if (_driverMode) await ApproachAsync(screen, token);
        else MoveMouse(screen);
        await Task.Delay(_random.Next(settleMin, settleMax), token);
        if (stillWanted?.Invoke() == false || !AtClickTarget(client, screen)) return false;
        await PressTime.HoldAsync(down => SendMouse(right ? (down ? Win32.MOUSEEVENTF_RIGHTDOWN : Win32.MOUSEEVENTF_RIGHTUP)
            : (down ? Win32.MOUSEEVENTF_LEFTDOWN : Win32.MOUSEEVENTF_LEFTUP)),
            PressTime.Tap(), token);
        return true;
    }

    /// <summary>The mouse over a point of the game, left there (in the background only the game is told where it is).</summary>
    private async Task HoverAsync(Point client, CancellationToken token)
    {
        if (_background && !_driverMode)
        {
            nint lParam = (nint)((client.Y << 16) | (client.X & 0xFFFF));
            Win32.PostMessage(_window.Handle, Win32.WM_MOUSEMOVE, 0, lParam);
            return;
        }
        var screen = WindowService.ClientToScreen(_window, client);
        if (_driverMode) await ApproachAsync(screen, token);
        else MoveMouse(screen);
    }

    private bool AtClickTarget(Point client, Point screen)
    {
        var mapped = new Win32.POINT { X = client.X, Y = client.Y };
        return Win32.ClientToScreen(_window.Handle, ref mapped)
            && mapped.X == screen.X && mapped.Y == screen.Y
            && Win32.GetForegroundWindow() == _window.Handle && TouchTap.Shows(_window, screen)
            && Win32.GetCursorPos(out var cursor) && cursor.X == screen.X && cursor.Y == screen.Y;
    }

    private async Task<bool> ApproachAsync(Point target, CancellationToken token, Func<bool>? canMove = null)
    {
        foreach (var point in PointerPath.FromCursor(target))
        {
            token.ThrowIfCancellationRequested();
            if (canMove?.Invoke() == false) return false;
            MoveMouse(point);
            if (point != target) await Task.Delay(_random.Next(7, 14), token);
        }
        return true;
    }

    /// <summary>
    /// Moves the cursor and also sends a real mouse-move input event: some games ignore a
    /// bare cursor jump and only react (hover, attack cursor) to actual mouse input.
    /// </summary>
    private Point _mouseTarget;
    private void MoveMouse(Point screen)
    {
        if (_driverMode)
        {
            _driver!.Move(screen, _window.Handle);
            _mouseTarget = screen;
            return;
        }
        Win32.SetCursorPos(screen.X, screen.Y);
        var position = InterceptionKeyboard.Position(screen, SystemInformation.VirtualScreen);
        var input = new Win32.INPUT { type = Win32.INPUT_MOUSE };
        input.u.mi.dx = position.X;
        input.u.mi.dy = position.Y;
        input.u.mi.dwFlags = Win32.MOUSEEVENTF_MOVE | Win32.MOUSEEVENTF_ABSOLUTE | Win32.MOUSEEVENTF_VIRTUALDESK;
        Win32.SendInput(1, [input], Marshal.SizeOf<Win32.INPUT>());
    }

    private void SendMouse(uint flags)
    {
        if (_driverMode)
        {
            bool right = flags is Win32.MOUSEEVENTF_RIGHTDOWN or Win32.MOUSEEVENTF_RIGHTUP;
            bool down = flags is Win32.MOUSEEVENTF_LEFTDOWN or Win32.MOUSEEVENTF_RIGHTDOWN;
            _driver!.Button(right, down, _mouseTarget, _window.Handle);
            return;
        }
        var input = new Win32.INPUT { type = Win32.INPUT_MOUSE };
        input.u.mi.dwFlags = flags;
        Win32.SendInput(1, [input], Marshal.SizeOf<Win32.INPUT>());
    }

    private void SendKey(Keys key, bool down)
    {
        if (_driverMode)
        {
            lock (_held)
            {
                if (down && Win32.GetForegroundWindow() != _window.Handle)
                    throw new InvalidOperationException("Interception için oyun penceresi önde olmalı.");
                if (!down && !_held.Contains(key)) return;
                _driver!.Send(key, down, InterceptionKeyboard.Layout(_window.Handle));
                if (down) _held.Add(key); else _held.Remove(key);
            }
            return;
        }
        uint vk = (uint)(key & Keys.KeyCode);
        // Games read DirectInput scan codes, so send the scan code rather than the virtual key.
        ushort scan = (ushort)Win32.MapVirtualKey(vk, 0);
        if (_background)
        {
            // Same lock as the repeater: a repeat can never slip in after this key's key-up.
            lock (_held)
            {
                bool wasDown = _held.Contains(key);
                PostKey(vk, scan, IsExtended(key), down, repeat: down && wasDown);
                if (down) _held.Add(key); else _held.Remove(key);
            }
            return;
        }
        uint flags = Win32.KEYEVENTF_SCANCODE | (down ? 0 : Win32.KEYEVENTF_KEYUP);
        if (IsExtended(key))
            flags |= Win32.KEYEVENTF_EXTENDEDKEY;
        var input = new Win32.INPUT { type = Win32.INPUT_KEYBOARD };
        input.u.ki.wScan = scan;
        input.u.ki.dwFlags = flags;
        Win32.SendInput(1, [input], Marshal.SizeOf<Win32.INPUT>());
        lock (_held)
        {
            if (down) _held.Add(key); else _held.Remove(key);
        }
    }

    private void PostKey(uint vk, ushort scan, bool extended, bool down, bool repeat) =>
        Win32.PostMessage(_window.Handle, down ? Win32.WM_KEYDOWN : Win32.WM_KEYUP, (nint)vk,
            KeyMessageLParam(scan, extended, down, repeat));

    /// <summary>
    /// lParam of WM_KEYDOWN/WM_KEYUP: repeat count 1, scan code (bits 16–23), extended
    /// (bit 24), previous state (bit 30: key was already down) and transition (bit 31: up).
    /// </summary>
    internal static nint KeyMessageLParam(ushort scan, bool extended, bool down, bool repeat)
    {
        long value = 1 | ((long)(scan & 0xFF) << 16);
        if (extended) value |= 1L << 24;
        if (!down || repeat) value |= 1L << 30;
        if (!down) value |= 1L << 31;
        return (nint)value;
    }

    /// <summary>
    /// A real keyboard repeats a held key ~30×/s. Messages carry no "is held" state, so a game
    /// reading them sees the key held only while key-down messages keep coming.
    /// </summary>
    private async Task RepeatHeldKeysAsync()
    {
        try
        {
            while (!_cts.Token.IsCancellationRequested)
            {
                await Task.Delay(PressTime.Vary(100), _cts.Token);
                lock (_held)
                {
                    if (_driverMode)
                    {
                        if (Win32.GetForegroundWindow() != _window.Handle)
                        {
                            try { ReleaseAll(); }
                            catch (InvalidOperationException) { _held.Clear(); } // the board gone: the executor drops it at its next action
                        }
                        continue;
                    }
                    foreach (var key in _held)
                    {
                        uint vk = (uint)(key & Keys.KeyCode);
                        PostKey(vk, (ushort)Win32.MapVirtualKey(vk, 0), IsExtended(key), down: true, repeat: true);
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (InvalidOperationException ex) { Fail(ex); }
    }

    private static bool IsExtended(Keys key) => key is Keys.Left or Keys.Right or Keys.Up or Keys.Down
        or Keys.Insert or Keys.Delete or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown;

    /// <summary>
    /// The driver failed (the USB board pulled out, a write timed out): the held keys let go if it still can, else
    /// forgotten (the board lets everything go itself when its line closes or after 3 s of silence), and the driver
    /// dropped: opened anew by the next action (the board found again). Before, the failed one was kept, every later
    /// key failed, and a key held at that moment stopped the bot with an input error.
    /// </summary>
    private void DropDriver()
    {
        try { ReleaseAll(); }
        catch (InvalidOperationException) { }
        lock (_held)
            _held.Clear();
        _driver?.Dispose();
        _driver = null;
    }

    /// <summary>Never leave a key stuck down when the bot stops.</summary>
    private void ReleaseAll()
    {
        Keys[] held;
        lock (_held) held = [.. _held];
        InvalidOperationException? failure = null;
        foreach (var key in held)
        {
            try { SendKey(key, down: false); }
            catch (InvalidOperationException ex) { failure ??= ex; }
        }
        if (failure != null)
            throw new InvalidOperationException("Basılı tuşlar bırakılamadı: " + failure.Message, failure);
    }

    public void Dispose()
    {
        lock (_generationGate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        Interlocked.Exchange(ref _jobGuard, null)?.Dispose();
        _queue.Writer.TryComplete();
        _cts.Cancel();
        Background.WaitToEnd(_worker, TimeSpan.FromMilliseconds(1500), "Girdi gönderici");
        Background.WaitToEnd(_repeater, TimeSpan.FromMilliseconds(500), "Tuş tekrarlayıcı");
        _generation?.Dispose();
        _cts.Dispose();
    }
}
