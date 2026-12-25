using SekoBot.Input;
using SekoBot.Config;
using SekoBot.Memory;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// Answering a private message from Telegram: the text is queued; when no mob is on us (or after 30 s
/// at the latest) the brain waits, every held key is let go, and <see cref="WhisperSender"/> types it in
/// the game's message window. The result goes to the log and Telegram.
/// </summary>
internal sealed partial class BotEngine
{
    private static readonly TimeSpan WhisperWaitForFight = TimeSpan.FromSeconds(30);
    private readonly WhisperSender _whisper;

    private DmLayout? ReadMessagesNow()
    {
        lock (_worldGate) return _world?.ReadDmWindow();
    }
    private (string To, string Text, TimeSpan Since)? _pendingWhisper;
    private DmLayout? _dmLayout;

    /// <summary>Queues a message for a player (from Telegram). Returns what to answer there.</summary>
    public string QueueWhisper(string to, string text)
    {
        if (!BotRunning && !ScanningMarket)
            return "Bot çalışmıyor; mesaj yalnızca bot ya da pazar taraması çalışırken gönderilebilir.";
        lock (_botGate)
        {
            if (_whisper.Active || _pendingWhisper != null)
                return "Bir mesaj zaten gönderiliyor; birazdan tekrar dene.";
            _pendingWhisper = (to, text, _clock.Elapsed);
        }
        _log($"Telegram'dan mesaj: {to} ← {text}");
        return $"✉ {to} kişisine yazılacak: \"{text}\" ({(BotRunning ? "dövüş bitince, en geç 30 sn içinde" : "pazarda o anki dükkân okununca")}).";
    }

    /// <summary>The DM window, read only while a message is being sent (on the perception thread).</summary>
    private void ReadDmForWhisper() =>
        _dmLayout = _whisper.Active || _messageCloser.Active ? _world?.ReadDmWindow() : null;

    // ── The message window left open ──

    /// <summary>
    /// While the game's message window is open the bot presses nothing (the user may be writing). Left open it stopped the
    /// market watch ("dükkanı 45 sn içinde kapanmadı", 2026-12-24 13:50: ended by a restart of the game; 25: "ekran hazır
    /// değil") and on the farm the character would have stood there for ever. So: open this long and no key or mouse used
    /// all the while (or the game not even in front) — nobody writes, it is closed.
    /// </summary>
    internal static readonly TimeSpan MessageLeftAfter = TimeSpan.FromSeconds(20);
    /// <summary>In the market the user writing is waited for so long.</summary>
    private static readonly TimeSpan MessageWaitMost = TimeSpan.FromMinutes(10);
    private readonly WhisperSender _messageCloser;
    private readonly MessageLeft _messageLeft = new(), _messageLeftMarket = new();

    internal sealed class MessageLeft
    {
        private TimeSpan? _open, _behind;

        public bool Tick(TimeSpan now, bool open, TimeSpan idle, bool front)
        {
            if (!open)
            {
                _open = _behind = null;
                return false;
            }
            _open ??= now;
            _behind = front ? null : _behind ?? now;
            return now - _open >= MessageLeftAfter && (idle >= MessageLeftAfter || now - _behind >= MessageLeftAfter);
        }

        /// <summary>Tried to close: not again at once.</summary>
        public void Again() => _open = _behind = null;
    }

    private bool GameInFront => Native.Win32.GetForegroundWindow() == _window.Handle;

    /// <summary>Inside <see cref="_botGate"/> (farm): closes the message window left open; null: nothing to do about it.</summary>
    private IReadOnlyList<BotAction>? LeftMessageTick(GameState state)
    {
        if (_messageCloser.Active)
        {
            if (state.Dead)
                _messageCloser.Abort("karakter öldü");
            var closing = _messageCloser.Active && _dmLayout != null ? _messageCloser.Tick(state.Time, _dmLayout) : [];
            if (!_messageCloser.Active)
                LetGoTurn();
            return closing;
        }
        if (_whisper.Active || _selling || state.Dead || !_messageLeft.Tick(state.Time, state.Typing, Native.Win32.Idle(), GameInFront) || !TakeTurn())
            return null;
        _messageLeft.Again();
        _messageCloser.CloseOnly(state.Time);
        _log(MessageLeftText);
        return [];
    }

    private const string MessageLeftText = "Oyunun mesaj penceresi açık kalmış, 20 sn'dir kimse yazmıyor; kapatılıyor.";

    /// <summary>In the market: waits while the user writes, closes the window once nobody does. (Not open: nothing.)</summary>
    private async Task MessagesLeftAsync(InputExecutor input, CancellationToken token)
    {
        var since = _clock.Elapsed;
        while (MarketWindowNow() is { Readable: true, Window: GameWorldReader.MessageWindow } && _clock.Elapsed - since < MessageWaitMost)
        {
            if (!_messageLeftMarket.Tick(_clock.Elapsed, true, Native.Win32.Idle(), GameInFront))
            {
                await Task.Delay(500, token);
                continue;
            }
            _log(MessageLeftText);
            _messageCloser.CloseOnly(_clock.Elapsed);
            while (_messageCloser.Active)
            {
                foreach (var action in _messageCloser.Tick(_clock.Elapsed, ReadMessagesNow()))
                    await RunAsync(input, action, token);
                await Task.Delay(150, token);
            }
            _messageLeftMarket.Again();
        }
        _messageLeftMarket.Again();
    }

    /// <summary>Inside <see cref="_botGate"/>: this tick's actions while a message is sent, or null.</summary>
    private IReadOnlyList<BotAction>? WhisperTick(GameState state, BotProfile p)
    {
        var actions = new List<BotAction>();
        if (!_whisper.Active)
        {
            if (_pendingWhisper is not { } pending || _cleaner.Active)
                return null;
            bool fighting = state.Attackers.Count > 0 || state.Targets.Any(t => t.AttacksMe);
            if (fighting && state.Time - pending.Since < WhisperWaitForFight)
                return null;
            // Typing brings the game to the front too: not while another bot uses the screen.
            if (!TakeTurn())
                return null;
            _pendingWhisper = null;
            _whisper.Start(state.Time, pending.To, pending.Text);
            lock (_social)
                _social.ExpectOwn(pending.To, DateTime.Now);
            // Nothing may be held while typing (a held W would be typed into the box).
            actions.Add(new KeyUpAction(p.Keys.Attack));
            foreach (var key in new[] { p.Keys.MoveForward, p.Keys.MoveBack, p.Keys.MoveLeft, p.Keys.MoveRight })
                actions.Add(new KeyUpAction(key));
            return actions;
        }
        if (state.Dead || state.Hp is < 0.35)
            _whisper.Abort(state.Dead ? "karakter öldü" : "can çok düştü");
        else
            actions.AddRange(_whisper.Tick(state.Time, _dmLayout));
        if (!_whisper.Active)
        {
            WhisperEnded();
            LetGoTurn();
        }
        return actions;
    }

    /// <summary>The message's end told in the log and on Telegram.</summary>
    private void WhisperEnded()
    {
            string result = _whisper.Sent
                ? $"✉ Mesaj gönderildi: {_whisper.To} ← \"{_whisper.Text}\""
                : _whisper.Unsure
                ? $"✉ Mesaj yazılıp gönderildi, ama oyunda göründüğü doğrulanamadı: {_whisper.To} ← \"{_whisper.Text}\""
                : $"✉ Mesaj gönderilemedi ({_whisper.To}): {_whisper.Problem}";
            _log(_whisper.Unsure ? $"{result} [{_whisper.Seen}]" : result);
            Notify(result);
    }

    /// <summary>
    /// The market scan's turn to send a message from Telegram (the user 2026-12-21: answering those who write after the global
    /// message): the same steps as on the farm, driven here between two shops. True when one was sent (or tried).
    /// </summary>
    private async Task<bool> WhisperInMarketAsync(InputExecutor input, CancellationToken token)
    {
        (string To, string Text, TimeSpan Since) pending;
        lock (_botGate)
        {
            if (_whisper.Active || _pendingWhisper is not { } queued)
                return false;
            pending = queued;
            _pendingWhisper = null;
            _whisper.Start(_clock.Elapsed, pending.To, pending.Text);
        }
        lock (_social)
            _social.ExpectOwn(pending.To, DateTime.Now);
        while (_whisper.Active)
        {
            token.ThrowIfCancellationRequested();
            var world = World;
            if (world == null || world.Dead || world.Stats is { } stats && stats.HpFraction < 0.35)
            {
                _whisper.Abort(world == null ? "oyun okunamadı" : "can çok düştü");
                break;
            }
            foreach (var action in _whisper.Tick(_clock.Elapsed, ReadMessagesNow()))
            {
                // The sender waits on its own completions (typing, Enter); the others are waited for here.
                if (action.Completion is { } own)
                {
                    input.Enqueue(action);
                    try { await own.Task.WaitAsync(TimeSpan.FromSeconds(30), token); }
                    catch (TimeoutException) { }
                }
                else
                    await RunAsync(input, action, token);
            }
            await Task.Delay(150, token);
        }
        WhisperEnded();
        return true;
    }
}
