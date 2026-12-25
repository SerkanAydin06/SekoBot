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

/// <summary>The game windows: arranging them, the title strip's game menu, finding the games, connecting to one and letting go.</summary>
internal sealed partial class MainForm
{
    /// <summary>The game made big for a login try back where it was (unless the user moved it meanwhile).</summary>
    private void PutGameBack(BotEngine e)
    {
        _loginEnlarged = false;
        var seen = WindowLayout.Visible(e.Window.Handle);
        // Still where it was grown to (the user didn't put it elsewhere): back to its place.
        bool same = Math.Abs(seen.Left - _grownTo.Left) < 12 && Math.Abs(seen.Top - _grownTo.Top) < 12
                    && Math.Abs(seen.Width - _grownTo.Width) < 12 && Math.Abs(seen.Height - _grownTo.Height) < 12;
        if (same && !_beforeEnlarged.IsEmpty)
            WindowLayout.PutBack(e.Window.Handle, _beforeEnlarged);
        WindowLayout.TellAllMini();
        LetGoLoginTurn();
    }

    /// <summary>This SekoBot's game big (a band left under it for the bar); already big: all arranged again.</summary>
    private void FillWithGame()
    {
        if (_engine is not { } e || !Win32.IsWindow(e.Window.Handle))
        {
            WriteLog("Oyun bağlı değil.");
            return;
        }
        if (!WindowLayout.FillWithGame(e.Window.Handle, BottomBand))
            ArrangeAll();
        WindowLayout.TellAllMini();
    }

    /// <summary>Every game window side by side (a band left at the bottom), every SekoBot small under its game.</summary>
    private void ArrangeAll()
    {
        if (_profile.SingleGame && ArrangeSingle())
            return;
        int band = BottomBand;
        var near = _engine != null && Win32.IsWindow(_engine.Window.Handle) ? WindowLayout.Visible(_engine.Window.Handle) : Bounds;
        int count = WindowLayout.ArrangeGames(near, band);
        WriteLog(count == 0
            ? "Açık oyun penceresi bulunamadı."
            : $"{count} oyun penceresi ızgaraya dizildi (her biri kendi oranında küçüldü, sıkıştırılmadı); PARDUS oyunun yanında yan panele küçüldü.");
        WindowLayout.TellAllMini();
    }

    /// <summary>
    /// One game on this computer: the game at its set size in the top left corner, PARDUS (or its side panel in the
    /// small mode) on its right. False when there are several games (then they are arranged in a grid as before).
    /// </summary>
    private bool ArrangeSingle()
    {
        if (_engine is not { } e || !Win32.IsWindow(e.Window.Handle))
            return false;
        if (WindowService.GetOpenWindows().Count(w => w.IsMetin2) > 1)
            return false;
        var monitor = Screen.FromHandle(e.Window.Handle).WorkingArea;
        int side = (int)Math.Ceiling(WindowLayout.SidePanelWidth * WindowLayout.SideScale(monitor.Size, WindowLayout.GameDpi(e.Window.Handle)));
        // Automatic: the whole screen but the panel's strip (top to bottom, no gaps); a size chosen: that size.
        bool auto = _profile.SingleGameWidth <= 0 || _profile.SingleGameHeight <= 0;
        var want = auto ? new Size(3840, 2160) : new Size(_profile.SingleGameWidth, _profile.SingleGameHeight);
        var game = WindowLayout.PlaceSingle(e.Window.Handle, want, side, fill: auto);
        if (game.IsEmpty)
            return false;
        // PARDUS beside the game when it fits there (else it stays where it is).
        var work = Screen.FromRectangle(game).WorkingArea;
        if (Visible && WindowState == FormWindowState.Normal && game.Right + Width <= work.Right)
            Location = new Point(game.Right, work.Top);
        string size = Win32.GetClientRect(e.Window.Handle, out var client) ? $"{client.Right - client.Left}×{client.Bottom - client.Top}" : "";
        WriteLog($"Oyun {size} boyutunda{(auto ? " (ekrana göre en büyük)" : "")} sol üst köşeye yerleşti; PARDUS sağında.");
        _sidePanel?.Place();
        return true;
    }

    /// <summary>What the side panel is about: the work running (fishing, a market scan, the farm), else the page chosen.</summary>
    private int MiniMode() => _engine switch
    {
        { Fishing: true } or { FishingPaused: true } => FishingMode,
        { ScanningMarket: true } => MarketMode,
        { BotRunning: true } => FarmMode,
        _ => _mode,
    };

    /// <summary>The wait before the pull that caught the most so far (of those tried at least 5 times).</summary>
    private static FishPulls.Bin? BestPull(List<FishPulls.Bin> bins) => bins.Where(b => b.Pulls >= 5).OrderByDescending(b => b.Rate).FirstOrDefault();

    private MiniInfo MiniInfoNow()
    {
        Rectangle? game = null;
        if (_engine is { } engine && Win32.IsWindow(engine.Window.Handle) && !Win32.IsIconic(engine.Window.Handle))
            game = WindowLayout.Visible(engine.Window.Handle);
        var state = _engine?.State;
        var (hpPotions, mpPotions) = _engine?.PotionsLeft() ?? (null, null);
        // One PARDUS does farm, market and fishing: the side panel shows the work running now, else the page chosen —
        // also with no game tied yet (before, a market page without a game showed farm numbers: EXP, potions, items).
        int work = MiniMode();
        string? market = null;
        List<(string, string)>? chips = null;
        // Fishing with no game tied yet: its own tabs too, empty.
        var fish = work == FishingMode && !Vision ? new FishBoard(0, 0, 0, [], -1, []) : null;
        if (work == MarketMode)
        {
            if (_engine is not { } m)
                market = "Pazar · oyun bağlı değil";
            else
            {
                var c = m.MarketCounts;
                chips = [("DÜKKAN", c.Read.ToString("N0")), ("KELEPİR", c.Deals.ToString("N0")), ("ARANAN", c.Wanted.ToString("N0"))];
                var book = m.ScanningMarket ? m.CurrentMarket() : null;
                market = (m.ScanningMarket && m.MarketWatching ? $"{c.Round}. tur · " : "") + $"{c.Read:N0} dükkan okundu · {c.Deals} kelepir · {c.Wanted} aranan" +
                         (book != null ? $" · listede {book.Items:N0} ürün" : "");
            }
        }
        if (work == FishingMode)
        {
            if (_engine is not { } f)
                market = "🎣 Balık · oyun bağlı değil";
            else
            {
                var (casts, _, _, missed, caught) = f.FishCounts;
                var bins = f.PullBins();
                var best = BestPull(bins);
                double fished = f.FishingTime.TotalHours;
                // What the cards below don't show: the last pull, the best wait so far, how many an hour.
                chips = [("SON ÇEKİŞ", f.LastPullMs > 0 ? $"{f.LastPullMs / 1000.0:0.00} sn" : "—"), ("EN İYİ SÜRE", best?.Name ?? "—"),
                         ("SAATTE", fished >= 1 / 30.0 ? $"{caught / fished:N0} balık" : "—")];
                fish = new FishBoard(casts, caught, missed, [.. bins.Select(b => (b.Name, b.Rate, b.Caught, b.Pulls))], best == null ? -1 : bins.IndexOf(best), f.FishLog());
                market = !f.Fishing ? "🎣 Balık tutma kapalı"
                    : $"🎣 {caught}/{casts} yakalandı · %{(casts > 0 ? 100.0 * caught / casts : 0):0} başarı · {missed} kaçtı" +
                      (f.LastPullMs > 0 ? $" · son çekiş {f.LastPullMs / 1000.0:0.00} sn" : "");
            }
        }
        var sheet = Vision ? _engine?.VisionCharacter : null;
        return new MiniInfo((Vision ? sheet?.Name : _engine?.CharacterName) ?? "", _status.Text, _status.ForeColor, state?.Hp, state?.Mp,
            _statExpRate.Text, _statMobs.Text, work switch
            {
                MarketMode => _engine?.ScanningMarket == true || GoingBack,
                FishingMode => _engine?.Fishing == true || GoingBack,
                _ => _engine?.BotRunning == true || WaitingToGoOn || GoingBack,
            }, game,
            _engine is { } e && Win32.IsWindow(e.Window.Handle) ? e.Window.Handle : 0, hpPotions, mpPotions, Attack: _profile.Attack, Market: market,
            Exp10: Exp10(), Exp10Average: _exp10Average, Elapsed: ElapsedNow(), Events: Vision ? null : EventCardNow(),
            Items: Vision ? _engine?.VisionItemRows() : _engine?.SessionItems.Rows().Select(r => (r.Name, r.Picked, r.Thrown, r.Sold)).ToList(),
            Level: Vision ? sheet?.Level ?? 0 : _engine?.World?.Level ?? 0,
            Place: !Vision && _engine?.World is { Server.Length: > 0 } w ? w.Server + (w.Channel > 0 ? $" K{w.Channel}" : "") : "",
            ExpPercent: sheet is { } cs ? (cs.Exp + cs.Needed > 0 ? 100.0 * cs.Exp / (cs.Exp + cs.Needed) : null)
                : Vision ? null : _engine?.World is { Progress: { } p } && p.Exp + p.NeedExp > 0 && !BotEngine.IsLoginScreen(_engine.World.MapName) ? 100.0 * p.Exp / (p.Exp + p.NeedExp) : null,
            ToLevel: _engine?.Stats.Session?.ToLevel is TimeSpan toLevel ? "~" + Duration(toLevel) : "",
            ExpLeft: sheet is { Needed: > 0 } c2 ? Short(c2.Needed) : !Vision && _engine?.World is { Progress: { NeedExp: > 0 } left } ? Short(left.NeedExp) : "",
            WorkChips: chips, Board: work == MarketMode ? MarketBoardNow() : null, Fish: fish);
    }

    protected override void WndProc(ref Message m)
    {
        // Another SekoBot (or this one) arranged the windows: go small under the game.
        if (m.Msg == (int)WindowLayout.MiniMessage && m.WParam == 1)
            BeginInvoke(new Action(GoMini));
        // One SekoBot's "all bots" button: every SekoBot starts / pauses / stops its own work.
        if (m.Msg == (int)WindowLayout.AllMessage && m.LParam != Handle)
        {
            int what = (int)m.WParam;
            BeginInvoke(new Action(() => AllBots(what)));
        }
        base.WndProc(ref m);
    }

    private void DragWindow(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left)
            return;
        Win32.ReleaseCapture();
        Win32.SendMessage(Handle, 0x00A1, 2, 0);
    }

    /// <summary>Game windows first; every other window only as a fallback.</summary>
    private void ShowGameMenu()
    {
        _gameMenu.Items.Clear();
        if (_engine != null)
        {
            _gameMenu.Items.Add("Bağlantıyı kes", null, (_, _) => Disconnect("Bağlantı kapatıldı."));
        }
        else
        {
            RefreshWindows();
            foreach (var w in _games)
            {
                var window = w;
                _gameMenu.Items.Add($"★  {w.Title}   ({w.Width}×{w.Height}{(w.IsMinimized ? ", küçültülmüş" : "")})",
                    null, (_, _) => Connect(window));
            }
            if (_games.Count == 0)
                _gameMenu.Items.Add(new ToolStripMenuItem($"{_profile.GameWindowTitle} açık değil") { Enabled = false });
            if (_others.Count > 0)
            {
                var more = new ToolStripMenuItem("Diğer pencereler");
                foreach (var w in _others)
                {
                    var window = w;
                    more.DropDownItems.Add(w.Title, null, (_, _) => Connect(window));
                }
                _gameMenu.Items.Add(new ToolStripSeparator());
                _gameMenu.Items.Add(more);
            }
        }
        _gameMenu.Show(_gameButton, new Point(0, _gameButton.Height));
    }

    private void RefreshWindows()
    {
        if (_engine != null)
            return;
        try
        {
            var all = WindowService.GetOpenWindows();
            _games = all.Where(w => w.IsMetin2).ToList();
            _others = all.Where(w => !w.IsMetin2).ToList();
            var ready = _games.Where(w => !w.IsMinimized).ToList();
            string waiting = _games.Count switch
            {
                0 => $"{_profile.GameWindowTitle} bekleniyor.\nOyun açılınca kendiliğinden bağlanır.",
                _ when ready.Count == 0 => $"{_profile.GameWindowTitle} simge durumunda.\nOyunu aç, kendiliğinden bağlanır.",
                1 => $"{_profile.GameWindowTitle} bulundu, bağlanılıyor…",
                _ => $"{_games.Count} oyun penceresi açık.\nSağ üstten 'Oyunu seç' ile birini seç."
            };
            _preview.Placeholder = waiting;
            _preview.Invalidate();

            // Each SekoBot takes a game no other SekoBot is connected to (the oldest one first).
            // Waiting for its own game (closed, being updated): only the one from its own folder.
            var free = ready.Where(w => !Instance.GameTaken(w.ProcessId) && MayTake(w)).OrderBy(w => GameStarted(w.ProcessId)).ToList();
            if (!_autoAttached && free.Count > 0 && (free.Count == 1 || _games.Count > 1))
            {
                _autoAttached = true;
                BeginInvoke(new Action(() => Connect(free[0])));
            }
        }
        catch (Exception ex)
        {
            WriteLog("Pencere tarama hatası: " + ex.Message);
        }
        UpdateControls();
    }

    private void Connect(WindowInfo window)
    {
        if (_engine != null || _updating)
            return;
        if (!WindowService.IsAlive(window, out string error))
        {
            WriteLog(error);
            RefreshWindows();
            return;
        }
        try
        {
            var engine = new BotEngine(window, _profile, message => PostLog(message));
            engine.CaptureFailed += message => PostUi(() =>
            {
                if (_engine != engine)
                    return;
                // The game closed: connect again by itself when it is back. (Not when capture
                // failed on a live window, or it would reconnect and fail in a loop.)
                if (!WindowService.IsAlive(engine.Window, out _))
                {
                    _autoAttached = false;
                    GameGone(engine);
                }
                Disconnect(message);
            });
            engine.AreaScanFinished += _ => PostUi(() => { SaveProfile(); UpdateControls(); UpdateStats(); });
            engine.StallReadFinished += _ => PostUi(() =>
            {
                UpdateControls();
                UpdateStats();
                ShowVisionMarket(force: true);
            });
            engine.MarketScanFinished += _ => PostUi(() =>
            {
                UpdateControls();
                UpdateStats();
                if (_engine == engine && engine.KickedWhileWorking && _profile.AutoLogin)
                    Remember(engine, MarketMode); // logged in again and gone on with
                else if (_engine == engine && engine.MarketWatchFailed)
                    MarketFailed();
                // The market window opens only when the user opens it (the user 2026-12-21: it opened by itself when the scan stopped).
            });
            engine.BotStopped += reason => PostUi(() =>
            {
                _stopReason = reason;
                PinnedStopped(reason);
                UpdateControls();
                UpdateStats();
                // The user's stop that waited for the fight: a pending update may install now, as on any user stop.
                if (_updateAfterStop && _pendingUpdate is PreparedUpdate pending)
                    Background.Forget(ApplyUpdateAsync(pending), "Güncellemenin kurulması");
                _updateAfterStop = false;
            });
            engine.FishQuestion += showing => PostUi(() => FishQuestionShown(showing));
            engine.FishingFinished += _ => PostUi(() => { UpdateControls(); UpdateStats(); });
            _engine = engine;
            Instance.TakeGame(window.ProcessId);
            engine.Start(previewFps: 30);
            engine.ShowingPreview(GameViewShown);
            _frameSequence = 0;
            _gameMinimized = false;
            _restoreSince = _nextRestore = DateTime.MinValue;
            _autoAttached = true;
            Reconnected(engine);
            _previewTimer.Start();
            SetStatus($"{window.Title}'e bağlı", Theme.Green);
            WriteLog($"Bağlandı: {window.Title} (PID {window.ProcessId}, {engine.Stats.CaptureName}).");
        }
        catch (Exception ex)
        {
            _engine?.Dispose();
            _engine = null;
            SetStatus("Bağlantı hatası", Theme.Red);
            WriteLog("Bağlanılamadı: " + ex.Message);
        }
        UpdateControls();
        UpdateStats();
    }

    private void Disconnect(string reason)
    {
        if (_engine == null)
            return;
        _previewTimer.Stop();
        _engine.Dispose();
        _engine = null;
        Instance.LeaveGame();
        _preview.Image = null;
        _preview.State = null;
        _preview.Overlay = "";
        _preview.Invalidate();
        SetStatus("Bağlı değil", Theme.Muted, filled: false);
        WriteLog(reason);
        RefreshWindows();
        UpdateStats();
    }
}
