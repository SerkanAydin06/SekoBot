using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Input;
using SekoBot.Memory;
using SekoBot.Recording;
using SekoBot.Vision;

namespace SekoBot.Bot;

internal sealed record EngineStats(
    string CaptureName, double CaptureFps, double AnalysisMs, BotPhase Phase,
    bool BotRunning, bool DryRun, int Cycles, int Potions, TimeSpan BotUptime,
    int Deaths, string Area, SessionReport? Session);

/// <summary>
/// Pipeline: capture → (latest frame only) → memory + perception → brain → input.
/// Each stage runs at its own pace; a slow stage only ever sees the newest frame,
/// so nothing queues up and latency stays flat.
/// </summary>
internal sealed partial class BotEngine : IDisposable
{
    /// <summary>The key that stops the bot (the user: "sadece F10 ve F11 olacak").</summary>
    internal const string StopKeys = "F11";

    private readonly WindowInfo _window;
    private readonly Action<string> _log;
    private readonly Brain _brain;
    private readonly CancellationTokenSource _cts = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly object _frameGate = new();
    private readonly object _botGate = new();

    private ICaptureSource? _capture;
    private Task? _loop;
    private Frame? _latest;
    private GameState? _state;
    private InputExecutor? _input;
    private TimeSpan _botStarted;
    private double _captureFps;
    private long _framesReceived;
    /// <summary>GPU capture was started again once after breaking (a second break goes on as before).</summary>
    private bool _wgcRetried;
    private int _previewFps;
    private ChannelWriter<Frame>? _writer;
    private SessionRecorder? _recorder;
    private bool _disposed;
    private readonly SessionStats _session = new();
    private readonly NoteFilter _notes = new();
    private readonly TickFaults _tickFaults = new();
    /// <summary>The input was held back because ticks failed (given back by the next good tick).</summary>
    private bool _heldForFaults;
    private bool _sessionStarted;
    private Vec3? _farmSpot;
    private DateTime _sessionStartedAt;
    /// <summary>Stopped for a while only (an out-of-game break, kicked to the login screen with the login on): the run
    /// goes on when the bot starts again — the counters kept, the time away not counted (the user: "her çıkıp girişte
    /// süre neden sıfırlanıyor? molada bot hâlâ çalışıyor").</summary>
    private bool _sessionHeld;
    private TimeSpan _heldAt, _heldTotal;
    /// <summary>Windows Esc doesn't reach (not on the screen though listed): left out.</summary>
    private readonly PopupGuard _popupGuard = new();
    /// <summary>The run is held (stopped for a while, going on when the bot starts again).</summary>
    public bool SessionHeld { get { lock (_botGate) return _sessionHeld; } }
    /// <summary>The summary of the last run (for the stop message), or null.</summary>
    private string? _lastSummary;

    /// <summary>The last farm run's summary (minutes, mobs, EXP, yang, potions, deaths), once one ended.</summary>
    public string? LastSummary => _lastSummary;
    private bool _statsOk = true, _statsWarned;
    private TimeSpan _statsFailSince = TimeSpan.FromDays(-1);

    public BotEngine(WindowInfo window, BotProfile profile, Action<string> log)
    {
        _window = window;
        _terrain.Trodden = _walked.Ground;
        _cleaner = new BagCleaner(ReadBagNow);
        _whisper = new WhisperSender(ReadMessagesNow);
        _messageCloser = new WhisperSender(ReadMessagesNow);
        Profile = profile;
        _log = log;
        _brain = new Brain(() => Profile) { LatestState = () => State, PickPressed = id => _pickProbe.Pressed(World, id, _clock.Elapsed, _brain?.PickWalking == true), SamePopupOpen = SamePopupOpen, ReviveState = () => World is { Dead: true, ReviveReady: true } && !_holdRevive ? State : null, JunkInBag = JunkInBag, Obstacles = _obstacles, Terrain = _terrain, NoGo = _noGo, Lore = SkillLore.Shared };
        if (ItemBook.FilePath == null)
            ItemBook.Load(Path.Combine(ProfileStore.Directory, "esya-bilgisi.json"));
        _session.PotionsRanOut += kind =>
        {
            if (World is { } w && IsLoginScreen(w.MapName))
                return; // the login screen shows an empty bag: not out of potions
            if (World?.Progress is { } bag && KindCount(bag, kind) > 0)
            {
                _log($"🧪 {kind} iksiri tuşundaki bitti; çantada {KindCount(bag, kind):N0} tane daha var, tuşa konacak.");
                return; // only the key's: not a warning
            }
            _log($"⚠ {kind} iksiri bitti! Envanterde kalmadı.");
            Notify($"⚠ {kind} iksiri bitti!");
        };
    }

    /// <summary>The game's login / character screen (map "loginMain"): kicked out — maintenance or the connection lost.</summary>
    internal static bool IsLoginScreen(string map) => map.Contains("login", StringComparison.OrdinalIgnoreCase);

    /// <summary>The selling trip's step in words (walking there, selling, walking back).</summary>
    private volatile string _sellStage = "";

    /// <summary>
    /// What the bot is doing now, in words, for the status line and the mini bar: the engine's own work first
    /// (selling, throwing items, the M map, changing channel…), else the brain's (walking to the area, a mob…).
    /// </summary>
    public string ActivityText
    {
        get
        {
            if (Profile.ScreenPlay)
                return VisionDoingText;
            if (_selling)
                return _sellStage.Length > 0 ? _sellStage : "💰 Satış yapılıyor";
            if (_holdRevive)
                return "⚔ Öldü: öldüren oyuncunun gitmesi bekleniyor";
            if (_channelSince != null)
                return "🔀 Kanal değiştiriliyor";
            if (_cleaner.Active)
                return "🗑 Envanterdeki eşyalar atılıyor";
            if (_tidying)
                return "Ekranda açık kalan pencereler kapatılıyor";
            return _brain.Doing ?? _brain.Phase.ToTurkish();
        }
    }

    /// <summary>The bot (or fishing) was working when the game fell to the login screen: only then is the
    /// login tried again by itself (a bot left standing has no reason to log in).</summary>
    public bool KickedWhileWorking { get; set; }

    /// <summary>The world last seen in the game (not on the login screen): the session's map and level.</summary>
    private WorldSnapshot? _lastInGame;

    public WindowInfo Window => _window;
    public bool GameMinimized => WindowService.IsMinimized(_window);
    public BotProfile Profile { get; set; }
    public GameState? State => Volatile.Read(ref _state);
    public string StatsSource => _memoryStatus;
    /// <summary>False while the game's memory could not be read for a while.</summary>
    public bool StatsOk => Volatile.Read(ref _statsOk);

    /// <summary>Raised from a worker thread when capture stops or the bot stops itself.</summary>
    public event Action<string>? CaptureFailed;
    public event Action<string>? BotStopped;

    public void Start(int previewFps)
    {
        var channel = Channel.CreateBounded<Frame>(
            new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true },
            dropped => dropped.Dispose());
        _previewFps = previewFps;
        _writer = channel.Writer;
        StartCapture(CaptureFactory.Create(_window, previewFps, _log));
        _loop = Task.Run(() => RunAsync(channel.Reader, _cts.Token));
        Background.Run(() => Background.SuperviseAsync(WatchMenuAsync, "Oyun menüsü nöbeti", _cts.Token), "Oyun menüsü nöbeti");
    }

    private bool _previewShown = true;
    private PlayerVideos? _playerVideos;
    private StuckVideos? _stuckVideos;

    /// <summary>How often the bot looks: as set; playing from the picture as often as it can (30 a second).</summary>
    private static int LookFps(BotProfile p) => p.ScreenPlay ? 30 : Math.Clamp(p.PerceptionFps, 1, 30);

    /// <summary>
    /// The live picture on screen or not (the side panel hides it): unseen, the game is captured only as
    /// often as the bot looks (Perception fps) instead of 30 times a second — less work with many bots.
    /// </summary>
    public void ShowingPreview(bool shown)
    {
        _previewShown = shown;
        if (_capture is { } c)
            c.MaxFps = shown ? _previewFps : Math.Min(LookFps(Profile), _previewFps);
    }

    // Memory mode farming sees nothing on the picture: it is copied only now and then (somebody may ask for it), not for
    // every look. In a virtual machine that copying was most of what PARDUS cost.
    private volatile bool _plainFarm;
    private long _picturedAt, _picturesUntil;
    internal static readonly TimeSpan PictureEvery = TimeSpan.FromMilliseconds(500);

    private bool WantsPixels()
    {
        long now = Stopwatch.GetTimestamp();
        if (_plainFarm && !_previewShown && now > Interlocked.Read(ref _picturesUntil)
            && Stopwatch.GetElapsedTime(Interlocked.Read(ref _picturedAt), now) < PictureEvery)
            return false;
        Interlocked.Exchange(ref _picturedAt, now);
        return true;
    }

    /// <summary>Killing mobs from memory, nothing of the screen looked at: not dead, not at the bag, the shop, a video…</summary>
    private bool PlainFarm(WorldSnapshot? world, BotProfile profile) =>
        !profile.ScreenPlay && world is { Dead: false, ReviveReady: false } && BotRunning && !ScanningMarket && !Fishing && !SellingNow && !_selling
        && !_cleaner.Active && !_refill.Active && !_points.Active && !_tidying && !_whisper.Active && _channelSince == null && _playerVideos?.Filming != true && _stuckVideos?.Filming != true
        && DateTime.Now > _noticeLookUntil && Volatile.Read(ref _recorder) == null;

    private LoadMeter? _load;
    private readonly FreezeMeter _freezes = new();
    private DateTime _freezesToldAt;

    /// <summary>The game drew nothing for this long, up to now.</summary>
    internal double GameStillMsNow => _freezes.StillMs(Stopwatch.GetTimestamp());

    private void StartCapture(ICaptureSource capture)
    {
        _freezes.Restart();
        _capture = capture;
        if (!_previewShown)
            capture.MaxFps = Math.Min(LookFps(Profile), _previewFps);
        capture.WantsPixels = WantsPixels;
        capture.Failed += message => OnCaptureFailed(capture, message);
        _log("Yakalama yöntemi: " + capture.Name);
        capture.Start(_writer!);
    }

    /// <summary>
    /// GPU capture broke: it is started again once (it sees the game even behind other windows); breaking again before
    /// delivering anything, it falls back to GDI.
    /// </summary>
    private void OnCaptureFailed(ICaptureSource capture, string message)
    {
        if (_disposed || !ReferenceEquals(capture, _capture))
            return;
        if (capture is WgcCapture && !_wgcRetried)
        {
            _wgcRetried = true;
            capture.Dispose();
            if (CaptureFactory.TryWgc(_window, _previewFps, _log) is { } again)
            {
                _log(message + " GPU yakalama yeniden başlatılıyor.");
                Interlocked.Exchange(ref _framesReceived, 0);
                StartCapture(again);
                return;
            }
            _log(message + " GDI yakalamaya geçiliyor.");
            StartCapture(new GdiCapture(_window, _previewFps));
            return;
        }
        if (capture is WgcCapture && Interlocked.Read(ref _framesReceived) == 0)
        {
            _log(message + " GDI yakalamaya geçiliyor.");
            capture.Dispose();
            StartCapture(new GdiCapture(_window, _previewFps));
            return;
        }
        CaptureFailed?.Invoke(message);
    }

    private async Task RunAsync(ChannelReader<Frame> frames, CancellationToken token)
    {
        var lastAnalysis = TimeSpan.FromDays(-1);
        var fpsWindow = Stopwatch.StartNew();
        int fpsFrames = 0;
        try
        {
            await foreach (var frame in frames.ReadAllAsync(token))
            {
                fpsFrames++;
                Interlocked.Increment(ref _framesReceived);
                if ((!frame.HasPixels || _freezes.Differs(frame.Data.AsSpan(0, frame.Stride * frame.Height), frame.Stride)) && _freezes.Drawn(frame.CreatedAt) is { } froze && (BotRunning || ScanningMarket || Fishing))
                    _log($"❄ Oyun {froze / 1000:0} saniye dondu (hiçbir şey çizmedi); o sırada bir şey yapılamadı.");
                // The load line is of the farm; at the market this is what a slow reading comes from.
                if (ScanningMarket && DateTime.Now - _freezesToldAt >= TimeSpan.FromMinutes(10))
                {
                    if (_freezesToldAt != default && _freezes.Take() is { Length: > 0 } stood)
                        _log($"❄ Son 10 dakikada {stood}.");
                    _freezesToldAt = DateTime.Now;
                }
                if (fpsWindow.Elapsed.TotalSeconds >= 1)
                {
                    _captureFps = fpsFrames / fpsWindow.Elapsed.TotalSeconds;
                    fpsFrames = 0;
                    fpsWindow.Restart();
                }

                var now = _clock.Elapsed;
                var profile = Profile;
                // 0.8: a frame coming a little early still counts (captured at just this rate when the picture is hidden).
                if (now - lastAnalysis >= TimeSpan.FromSeconds(0.8 / LookFps(profile)))
                {
                    lastAnalysis = now;
                    try
                    {
                        var watch = Stopwatch.StartNew();
                        // GÖRÜNTÜ mode: the game's memory not read at all (the user: "bellekten hiç bi bilgi almaması lazım").
                        bool vision = profile.ScreenPlay;
                        var readFrom = WorkShare.Begin();
                        var world = vision ? NoMemory() : ReadWorld(now);
                        WorkShare.Add("bellek", readFrom);
                        var viewFrom = WorkShare.Begin();
                        bool memoryReady = TrackMemory(vision || world != null, now);
                        var state = new GameState(now, frame.Width, frame.Height,
                            world?.Stats?.HpFraction, world?.Stats?.MpFraction, world?.TargetHp, 0)
                        {
                            Position = world?.Player,
                            Camera = world?.Camera,
                            MapName = world?.MapName ?? "",
                            Home = vision ? null : _botHome,
                            Walking = Walking(world, now),
                            Dead = world?.Dead == true,
                            Stunned = world?.Stunned == true,
                            TargetSpot = MemoryTargetSpot(world, frame.Width, frame.Height),
                        };
                        if (world is { Dead: true })
                            state = state with { ReviveReady = world.ReviveReady, HoldRevive = _holdRevive, ReviveInTown = _townRevive };
                        if (BotRunning && !state.Dead)
                        {
                            var (windows, ignored) = _popupGuard.Filter(world?.OpenWindows);
                            if (ignored != null)
                                _log($"'{ignored}' penceresi ekranda değil (Esc oyun menüsünü açtı); yok sayılıyor, menü kapatılıp devam ediliyor.");
                            string? window = PopupWatch.Target(windows);
                            _popupGuard.Closing(window, PopupWatch.CloseKey(window, profile.Keys) == profile.Keys.CloseWindow);
                            state = state with
                            {
                                WindowsUnreadable = world?.OpenWindows == null,
                                PopupTarget = window,
                                Typing = world?.OpenWindows?.Contains(GameWorldReader.MessageWindow) == true,
                            };
                        }
                        var view = MemoryView(world, profile, frame.Width, frame.Height, DumpSpot(now), fit: !_fitRelaxed,
                            others: world == null ? null : _othersMobs.Look(world, now, name => OwnCharacters.Has(name) || name == profile.FollowName));
                        var mobs = view?.Mobs ?? [];
                        if (!profile.NavigateMode)
                            mobs = mobs.Where(m => !RecentlyMissed(m, now)).ToList();
                        state = state with
                        {
                            MobCandidates = mobs,
                            PriorityMobs = view?.Priority ?? [],
                            Drops = view?.Drops ?? [],
                            Junk = view?.Junk ?? [],
                            FarDrops = FarDrops(world, profile, frame.Width, frame.Height, now),
                            FreeSlots = world?.Progress?.FreeSlots(),
                            NearbyPickupId = profile.PickUpDrops ? null : NearbyPickup(world, profile, DumpSpot(now)),
                            Picks = PicksNear(world, profile, DumpSpot(now)),
                            JunkNearMetres = NearestJunkMetres(world, profile, DumpSpot(now)),
                            Attackers = view?.Attackers ?? [],
                            // Players who attacked us, close by, are fought like a mob attacking us.
                            Targets = world != null ? [.. view?.Targets ?? [], .. EnemyTargets(world, profile, frame.Width, frame.Height)] : view?.Targets ?? [],
                            Bodies = BodiesAround(world),
                            AttackPower = world?.AttackPower ?? 0,
                            Effects = world?.Effects,
                            Slot5Item = world?.Progress?.QuickSlotVnum(5),
                            Hotspot = Hotspot(world, profile, now),
                            Follow = profile.Attack ? null : FollowWho(world?.Players, world?.Player, CharacterName, profile.FollowName),
                            FarmSpot = _farmSpot,
                            Skills = SkillKeys(world, profile),
                            SkillsOffSlots = SkillsOffSlots(world, profile),
                            MpPoints = world?.Stats?.Mp,
                            // What the key can still drink: 0 once the game emptied it (then the bot gets away safely).
                            // An empty read (going to the login screen, just logged in) is no count (seen: "0 left", stopped).
                            // Every HP potion counts (the key gets the next one when it runs out, bought ones too).
                            HpPotionsLeft = world is null || !BagRead(world) ? null
                                : Math.Max(Potion(world, profile.Keys.HpPotion)?.Drinkable ?? 0, KindCount(world.Progress!, "HP")),
                            SavePotions = BotRunning && !vision && SavePotions(world, profile, now),
                            BuysPotions = !vision && profile.BuyPotions && world != null && PotionShop(world) != null,
                            AnalysisMs = watch.Elapsed.TotalMilliseconds,
                        };
                        WorkShare.Add("görünüm", viewFrom);
                        var restFrom = WorkShare.Begin();
                        // GÖRÜNTÜ: the state is the screen's (written by VisionTick); this one has no HP / MP (the panel
                        // showed them empty a moment now and then).
                        if (!vision)
                            Volatile.Write(ref _state, state);
                        if (world != null && !vision)
                        {
                            KeepDeathScreens(frame, world);
                            DeathNoteTick(state, world, now);
                            TimeUseTick(now);
                        }
                        // Farming only: in the town and the market there is always someone.
                        _playerVideos ??= new(_log);
                        _playerVideos.Tick(frame, !vision && BotRunning && !ScanningMarket && !SellingNow ? world : null, CharacterName, now);
                        _stuckVideos ??= new(_log);
                        _stuckVideos.Tick(frame, !vision && BotRunning && !ScanningMarket && !Fishing && world is { Dead: false },
                            _brain.TakeBlockedBy() is { } by && !SellingNow ? by : null, SellingNow ? "satış yolu" : _brain.Doing ?? "", !_playerVideos.Filming, CharacterName, now);
                        // Playing from the picture: memory does nothing for the bot (it is only compared with).
                        if (profile.ScreenPlay)
                            VisionTick(frame, now, profile);
                        // No memory (loading screen): the bot waits.
                        else if (memoryReady)
                        {
                            if (world != null)
                                BotCheckTick(world);
                            if (world != null && BotRunning)
                            {
                                _session.Update(world, now, PotionVnum(world, profile.Keys.HpPotion), PotionVnum(world, profile.Keys.MpPotion));
                                KeepMemoryRunTick(world, now);
                                CheckSafety(world, profile);
                                CheckPotionKeys(world, profile);
                                PotionPaceTick(world, profile, now);
                                WatchTick(world, profile, now);
                                StuckTick(world, profile, now);
                                if (_pickProbe.Tick(world, now) is { } took)
                                    _log(took);
                                if (profile.Attack)
                                    FitTick(world, profile, now);
                                var socialFrom = WorkShare.Begin();
                                SocialTick(world, profile, now);
                                WorkShare.Add("(mesajlar)", socialFrom);
                                NotifyEvents(world);
                                BonusTick(world, profile, now);
                            }
                            // In the market (the bot not farming): messages, requests and our name in the chat are
                            // still told (the user 2026-12-21: an answer to the global message must reach Telegram).
                            // Fishing the same (the user 2026-12-22: bans, system messages, GM, whispers while fishing too).
                            else if (world != null && (ScanningMarket || Fishing))
                                SocialTick(world, profile, now, market: true);
                            if (world != null)
                            {
                                var bagFrom = WorkShare.Begin();
                                TrackPicked(world, now);
                                WorkShare.Add("(çanta)", bagFrom);
                                NoticeTownNpcs(world, now);
                                WatchMapNpcs(world, now);
                                RouteRecordWorld(world, now);
                            }
                            WatchMarket(world, now);
                            MarketLoginTick(world, now);
                            WatchTerrain(world, now);
                            ReadBagForCleaning();
                            LookForNotice(frame);
                            ReadDmForWhisper();
                            WorkShare.Add("izleme", restFrom);
                            var brainFrom = WorkShare.Begin();
                            var (phase, actions) = TickBot(state);
                            WorkShare.Add("karar", brainFrom);
                            // Recording is a side job: its error must not count as a failed tick (that would release
                            // the keys and, if it stays, stop a bot that reads the game well).
                            if (Volatile.Read(ref _recorder) is { } recorder)
                                Background.Step("Oturum kaydı", () => recorder.Record(frame, state, phase, actions, IsImportant(actions, profile)));
                        }
                        _plainFarm = PlainFarm(world, profile);
                        if ((BotRunning || ScanningMarket || Fishing) && (_load ??= new((int)_window.ProcessId)).Tick(now, watch.Elapsed, frame.HasPixels, often: ScanningMarket) is { } load)
                            _log(load + (_freezes.Take() is { Length: > 0 } stood ? $" [❄ {stood}]" : ""));
                        if (_tickFaults.Succeeded(now) is string back) _log(back);
                    }
                    catch (Exception ex)
                    {
                        _plainFarm = false;
                        TickFailed(ex, now);
                    }
                }

                if (!frame.HasPixels)
                {
                    frame.Dispose();
                    continue;
                }
                lock (_frameGate)
                {
                    _latest?.Dispose();
                    _latest = frame;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            CaptureFailed?.Invoke("İşlem hattı hatası: " + ex.Message);
        }
    }

    /// <returns>The brain's phase and every action it produced this tick (for recording).</returns>
    private (BotPhase Phase, IReadOnlyList<BotAction> Actions) TickBot(GameState state)
    {
        string? stopReason = null;
        bool userAsked = false;
        IReadOnlyList<BotAction> actions;
        BotPhase phase;
        lock (_botGate)
        {
            if (_input == null)
                return (BotPhase.Stopped, Array.Empty<BotAction>());
            // Kicked to the login screen (maintenance, the connection lost): the bag reads empty there — not
            // "out of potions" (seen 2026-11-20 10:03, every bot); stopped with the real reason.
            var seen = World;
            if (seen != null && !IsLoginScreen(seen.MapName))
                _lastInGame = seen;
            if (seen != null && IsLoginScreen(seen.MapName))
            {
                KickedWhileWorking = true;
                actions = [new StopAction("oyundan atıldı, giriş ekranında (bakım ya da bağlantı koptu)")];
            }
            else if (_stuckStop is { } stuck)
            {
                _stuckStop = null;
                actions = [new StopAction(stuck)];
            }
            // Off to a market NPC to sell: that trip drives the character, the brain waits.
            else
            {
                // Dead on the way to the shop (seen: VaSPeN lay dead while the trip "walked" on for 5 minutes), or
                // nearly so with mobs on it: the trip is given up, the brain revives / fights (the sale is tried later).
                if (_selling && (state.Dead || state.Hp is < SellAbortHp && (state.Attackers.Count > 0 || state.Targets.Any(t => t.AttacksMe))))
                    AbortSellTrip(state.Dead ? "karakter öldü" : "can çok azaldı, moblar saldırıyor");
                bool guard = !state.Dead && !_selling && !_cleaner.Active && !_refill.Active && !_points.Active && !_tidying
                    && !(_leftoverCheckUntil > DateTime.Now && _bagLayout is { } remaining && LeftOpen(remaining))
                    && !_whisper.Active && _channelSince == null && (state.WindowsUnreadable || state.PopupTarget != null || state.Typing);
                actions = !state.Dead && NoticeTick(state) is { } notice ? notice : LeftMessageTick(state) is { } closing ? closing : guard ? _brain.Tick(state) : _selling ? _tripWalking ? _brain.PotionTick(state) : [] : PvpTick(state, Profile) ?? CrowdTick(state, Profile) ?? WhisperTick(state, Profile) ?? RefillTick(state, Profile) ?? PointsTick(state, Profile) ?? CleanTick(state, Profile) ?? _brain.Tick(state);
            }
            phase = _brain.Phase;
            // Throwing items away, putting a potion on its key: the game (and the cursor) stay for all the clicks,
            // not back and forth for each.
            _input.HoldFront = _cleaner.Active || _refill.Active || _points.Active || _channelSince != null;
            // Nothing (left) to do with the screen: the turn goes to the next bot.
            if (!_brain.WantsClean && !_tidying && FrontTurn.Shared.Mine)
                LetGoTurn();
            if (_brain.ProfileChanged)
            {
                // Learned (how many mobs this character takes on this map): kept with the character.
                _brain.ProfileChanged = false;
                try { ProfileStore.Save(Profile); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            if (_heldForFaults)
            {
                _input.ResumeInput();
                _heldForFaults = false;
            }
            foreach (var action in actions)
            {
                if (action is StopAction stop)
                {
                    stopReason = stop.Reason;
                    break;
                }
                if (action is NoteAction note)
                {
                    // The same routine note again within a few minutes isn't written (the log stayed unreadable).
                    if (_notes.ShouldWrite(note.Text, state.Time))
                        _log(note.Text);
                    if (note.Text.StartsWith("Tehlike:", StringComparison.Ordinal) && World is { } around)
                    {
                        _log(DangerNote.Of(around, state.Hp, _brain.HpPotionsPressed - _potionsAtDanger.Count, state.Time - _potionsAtDanger.At));
                        _potionsAtDanger = (state.Time, _brain.HpPotionsPressed);
                        if (_brain.Joiners.Told(state.Time) is { } joined)
                            _log(joined);
                    }
                    continue;
                }
                _input.Enqueue(action);
            }
            // Stopped by the user in a fight: the fight is finished first (seen: stopped among mobs, the character
            // stood still and died). Stopped once no mob attacks, the character is dead, or after a minute at most.
            if (stopReason == null && _stopAfterFight is { } later)
            {
                bool fighting = phase == BotPhase.Fighting || state.Attackers.Count > 0 || state.Targets.Any(t => t.AttacksMe);
                if (state.Dead || !fighting || _clock.Elapsed - _stopAfterFightAt >= StopAfterFightMost)
                {
                    stopReason = later;
                    userAsked = true;
                }
            }
        }
        if (stopReason != null)
        {
            // Kicked with the login on: logged in again and the work goes on — the run with it.
            bool hold = KickedWhileWorking && Profile.AutoLogin;
            StopBot(stopReason, hold);
            BotStopped?.Invoke(stopReason);
            if (userAsked)
                _log("⏹ Dövüş bitti; bot durduruldu.");
            else if (hold)
                Notify("⏸ " + char.ToUpper(stopReason[0]) + stopReason[1..] + "; oyuna yeniden girilince kaldığı yerden devam edilecek.");
            else if (stopReason.StartsWith(PinnedReason, StringComparison.Ordinal))
            {
                // Its own setting (the user: "sıkışma bildirimi isteğe bağlı olsun, varsayılan açık").
                if (Profile.NotifyStuck)
                    Notify("🧱 Bot durdu: " + stopReason + (_lastSummary is { } s0 ? "\n📊 " + s0 : "") + Hint("Yeniden başlatmak için: /basla"));
            }
            else
                Notify("⏹ Bot durdu: " + stopReason + (_lastSummary is { } s1 ? "\n📊 " + s1 : "") + Hint("Yeniden başlatmak için: /basla"));
        }
        return (phase, actions);
    }

    private static bool IsImportant(IReadOnlyList<BotAction> actions, BotProfile profile) =>
        actions.Any(a => a is StopAction ||
                         a is KeyTapAction tap && (tap.Key == profile.Keys.HpPotion || tap.Key == profile.Keys.MpPotion));

    // ── Recording ────────────────────────────────────────────────

    public bool IsRecording => Volatile.Read(ref _recorder) is { IsStopped: false };
    public SessionRecorder? Recorder => Volatile.Read(ref _recorder);

    /// <summary>Starts recording bar readings, decisions and frames into a new folder.</summary>
    public string StartRecording()
    {
        while (true)
        {
            var previous = Volatile.Read(ref _recorder);
            if (previous is { IsStopped: false }) return previous.Directory;
            var recorder = new SessionRecorder(SessionRecorder.NewDirectory(), Profile, _window.Title, _log);
            if (Interlocked.CompareExchange(ref _recorder, recorder, previous) == previous)
            {
                previous?.Dispose();
                _log("Kayıt başladı: " + recorder.Directory);
                return recorder.Directory;
            }
            recorder.Dispose();
        }
    }

    public void StopRecording()
    {
        var recorder = Interlocked.Exchange(ref _recorder, null);
        if (recorder == null)
            return;
        recorder.Dispose();
        _log($"Kayıt bitti: {recorder.Ticks:N0} tur, {recorder.FramesSaved:N0} kare, {recorder.Bytes / 1024.0 / 1024.0:0.0} MB.");
    }

    public bool StartBot(bool dryRun, out string error) => StartBot(dryRun, false, out error);

    public bool StartBot(bool dryRun, bool background, out string error)
    {
        // What the shops taught about bonuses: which weapons / armour are worth picking up for the bonus list.
        try { BonusKnowledge = BonusBook.Shared; }
        catch (IOException ex) { Trouble.Tell("Efsun bilgisi dosyası okunamadı; efsunlu eşyalar bu tur değerlendirilmiyor", ex); }
        error = "";
        if (GameMinimized)
        {
            error = "Oyun simge durumunda; önce oyunu geri aç.";
            return false;
        }
        // Memory is only read on the perception thread; here just look at what it last saw.
        var world = World;
        bool byScreen = Profile.ScreenPlay;
        if (world == null && !byScreen)
        {
            error = "Oyunun belleği okunamıyor (" + _memoryStatus + "). PARDUS'u yönetici olarak aç ve karakterle oyuna gir.";
            return false;
        }
        if (world != null && IsLoginScreen(world.MapName))
        {
            error = "Oyun giriş ekranında; önce karakterle oyuna gir.";
            return false;
        }
        if (ScanningArea || ScanningMarket || Fishing)
        {
            error = ScanningArea ? "Alan taranıyor; bitmesini bekle." : Fishing ? "Balık tutuluyor; önce onu durdur." : "Pazar taranıyor; önce onu durdur.";
            return false;
        }
        // In town with a farm area saved on this map: started all the same, it walks there (the user: from anywhere).
        if (!byScreen && world!.InSafeZone && Profile.StopInSafeZone && !GoingToFarm(world, Profile))
        {
            error = "Karakter güvenli bölgede (şehirde). Önce avlanma alanına git.";
            return false;
        }
        lock (_botGate)
        {
            if (_input != null)
                return true;
            if (World == null && !byScreen)
            {
                error = "Oyun belleği okunamıyor. Karakter verisi gelince tekrar dene.";
                return false;
            }
            try
            {
                _input = new InputExecutor(_window, dryRun, _log,
                    () => State is { TargetHp: not null } s ? s.HasTarget : null,
                    () => State?.TargetHp,
                    MarkMiss,
                    _ => { }, // the selected mob's place on screen comes from memory
                    background, verifyDriver: true);
            }
            catch (InvalidOperationException ex)
            {
                _driverUnavailable = InputDriver.Enabled;
                error = ex.Message;
                return false;
            }
            if (!dryRun) _driverUnavailable = false;
            bool goOn = _sessionHeld && _sessionStarted;
            _sessionHeld = false;
            var away = goOn ? _clock.Elapsed - _heldAt : TimeSpan.Zero;
            _heldTotal = goOn ? _heldTotal + away : TimeSpan.Zero;
            _botStarted = goOn ? _botStarted + away : _clock.Elapsed;
            _brain.Start(_clock.Elapsed, keepCounts: goOn);
            if (byScreen)
            {
                ResetVisionReads();
                Vision.Start(_clock.Elapsed);
                BeginClear(_clock.Elapsed);
                if (!goOn)
                {
                    lock (_chatGate) _chat = new ChatTally();
                    lock (_chatGate) _thrownNow.Clear();
                    // Started by the user: a new run from 0; a restart of its own goes on with what was kept on disk.
                    bool fromDisk = GoOnFromDisk;
                    VisionExp.Reset(goOnFromDisk: fromDisk);
                    if (!fromDisk)
                        Vision.ResetCounts();
                    FreshRun(fromDisk);
                }
                GoOnFromDisk = false;
            }
            else
            {
                if (!goOn)
                    FreshMemoryRun(GoOnFromDisk);
                GoOnFromDisk = false;
            }
            _cleaner.Abort(null, Profile, "");
            ForgetRefill();
            ForgetPoints();
            _whisper.Abort("");
            _pendingWhisper = null;
            _cleanTries = 0;
            _notes.Reset();
            if (goOn)
                _session.GoOn(away);
            else
            {
                _sessionItems.Reset();
                lock (_social)
                    _social.Reset();
                _session.Reset(_clock.Elapsed);
                _sessionStartedAt = DateTime.Now;
            }
            _players.Reset();
            ResetStuck();
            ResetFit();
            _farmSpot = UsableFarmSpot(World, Profile, out string? why);
            if (why != null)
                _log(why);
            _botHome = _farmSpot ?? World?.Player;
            _sessionStarted = true;
        }
        string how = Profile.ScreenPlay ? " (GÖRÜNTÜ modu)" : "";
        _log(dryRun ? "Bot kuru çalışmada başladı (girdi gönderilmez)."
            : background ? $"Bot başladı{how} (oyun arka planda kalabilir). Acil durdurma: {StopKeys}"
            : $"Bot başladı{how}. Acil durdurma: {StopKeys}");
        return true;
    }

    /// <param name="hold">Only for a while (a break, kicked with the login on): the run goes on at the next start.</param>
    /// <summary>The user's stop waiting for the fight to end (null: none).</summary>
    private string? _stopAfterFight;
    private TimeSpan _stopAfterFightAt;
    /// <summary>The fight is waited for this long at most before the user's stop.</summary>
    internal static readonly TimeSpan StopAfterFightMost = TimeSpan.FromSeconds(60);

    /// <summary>A stop asked while fighting waits for the fight to end.</summary>
    public bool StoppingAfterFight => Volatile.Read(ref _stopAfterFight) != null;

    /// <summary>
    /// The user's stop (button, panel, Telegram): in a fight it waits until no mob attacks (a minute at most);
    /// otherwise at once. F11 doesn't come here: it stops at once.
    /// </summary>
    /// <returns>True when the stop waits for the fight.</returns>
    public bool StopAfterFight(string reason)
    {
        lock (_botGate)
        {
            if (_input != null && _stopAfterFight == null && State is { } state && !state.Dead
                && (Profile.ScreenPlay ? _visionBrain is { InFight: true }
                    : _brain.Phase == BotPhase.Fighting || state.Attackers.Count > 0 || state.Targets.Any(t => t.AttacksMe)))
            {
                _stopAfterFight = reason;
                _stopAfterFightAt = _clock.Elapsed;
                return true;
            }
        }
        StopBot(reason);
        return false;
    }

    public void StopBot(string reason, bool hold = false)
    {
        _stopAfterFight = null;
        _sellCts?.Cancel(); // a sale trip stops with the bot
        ItemBook.SaveIfChanged();
        _sessionItems.Save(force: true);
        DayItems.Save(DateTime.Now, force: true);
        // What the bot picked (to throw / sell) is never lost: written at once when it stops.
        lock (_pickedItems)
        {
            _pickedItems.Save();
            _lootedItems.Save();
        }
        if (_obstacles.Changed)
            _obstacles.Save();
        if (_noGo.Changed)
            _noGo.Save();
        _brain.Lore.Save();
        // GÖRÜNTÜ: the farm area (and the bad spots found) written at once.
        if (Profile.ScreenPlay && _areaChecked)
            SaveVisionArea(_clock.Elapsed);
        if (Profile.ScreenPlay)
            VisionHeat.Shared.Save();
        StopSellTrip();
        lock (_journal)
            if (_journal.Changed)
                _journal.Save(JournalPath);
        InputExecutor? input;
        lock (_botGate)
        {
            input = _input;
            if (input is { UsesInterception: true, FatalError: not null }) _driverUnavailable = true;
            _heldForFaults = false;
            _input = null;
            _brain.Stop();
            _visionBrain?.Stop();
        }
        if (input == null)
            return;
        input.HoldFront = false;
        input.Dispose();
        _tidying = false;
        KeepMemoryRunAtStop();
        ShrinkAfterWork();
        FrontTurn.Shared.LetGo(); // another bot waiting can go on
        if (hold && _sessionStarted)
        {
            lock (_botGate)
            {
                _sessionHeld = true;
                _heldAt = _clock.Elapsed;
            }
            _lastSummary = null;
            _log($"Bot bekliyor: {reason}. Oturum sürüyor; yeniden başlayınca sayaçlar kaldığı yerden devam edecek.");
            return;
        }
        _sessionHeld = false;
        _log("Bot durdu: " + reason);
        WriteSessionReport(reason);
    }

    /// <summary>A held run given up (stopped by the user during a break, or the way back given up): its report written.</summary>
    public void EndHeldSession(string reason)
    {
        lock (_botGate)
        {
            if (!_sessionHeld || _input != null)
                return;
            _sessionHeld = false;
            _heldTotal += _clock.Elapsed - _heldAt;
        }
        _log("Bot durdu: " + reason);
        WriteSessionReport(reason);
    }

    /// <summary>Runs over a minute go into oturumlar.csv; the summary goes to the log.</summary>
    private void WriteSessionReport(string reason)
    {
        _lastSummary = null;
        var duration = DateTime.Now - _sessionStartedAt - _heldTotal;
        if (!_sessionStarted || duration < TimeSpan.FromMinutes(1))
            return;
        // GÖRÜNTÜ: the picture's numbers (memory's are none: "0 mob" was written after an hour of farming).
        if (Profile.ScreenPlay && _visionBrain is { } eyes)
        {
            double hours = Math.Max(1.0 / 60, duration.TotalHours);
            var (hp, mp) = VisionPotionsLeft;
            var exp = VisionExp;
            _lastSummary = $"{(int)duration.TotalMinutes} dk · {exp.Gained:N0} EXP" + (exp.PerHour is double perHour ? $" (saatte {perHour:N0})" : "")
                           + (exp.LevelsGained > 0 ? $" · +{exp.LevelsGained} seviye" : "") + $" · {eyes.Deaths} ölüm · " +
                           $"{VisionItems:N0} eşya toplandı · {VisionYang:N0} yang kazanıldı" +
                           (hp is int h ? $" · kalan iksir HP {h:N0}" + (mp is int m ? $", MP {m:N0}" : "") : "");
            _log("Oturum: " + _lastSummary);
            // Into oturumlar.csv too (the picture's numbers; the potions drunk aren't counted by the picture).
            var screenReport = new SessionReport(VisionKills, exp.Gained, exp.LevelsGained, VisionYang, exp.Last?.Level ?? 0, null, null,
                0, 0, hp, mp);
            AppendSessionLine(duration, FarmPlaceNow()?.Map ?? _bigFix?.Map ?? "", screenReport, eyes.Deaths, reason);
            return;
        }
        var world = World is { } now && !IsLoginScreen(now.MapName) ? now : _lastInGame ?? World;
        var report = _session.Report(world, _clock.Elapsed);
        _lastSummary = SessionLog.Summary(duration, report, _brain.Deaths);
        _log("Oturum: " + _lastSummary);
        if (_brain.Detours + _brain.NoWayMobs > 0)
            _log($"🗺 Harita: {_brain.Detours} kez engelin (duvar, kaya, ağaç) etrafından dolanıldı; " +
                 $"{_brain.NoWayMobs} mob ya da yerdeki eşyaya kısa yol olmadığı için gidilmedi.");
        AppendSessionLine(duration, world?.MapName ?? "", report, _brain.Deaths, reason);
    }

    private void AppendSessionLine(TimeSpan duration, string map, SessionReport report, int deaths, string reason)
    {
        try
        {
            SessionLog.Append(SessionLog.Line(_sessionStartedAt, _sessionStartedAt + duration, map, report, deaths, reason));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log("Oturum raporu yazılamadı: " + ex.Message);
        }
    }

    private volatile bool _driverUnavailable;
    internal bool DriverUnavailable => _driverUnavailable || FarmInputError != null;

    private bool TryOpenActivityInput([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out InputExecutor? input, out string error)
    {
        try
        {
            input = new InputExecutor(_window, false, _log, () => null, () => null, _ => { }, _ => { },
                background: true, verifyDriver: true);
            _driverUnavailable = false;
            error = "";
            return true;
        }
        catch (InvalidOperationException ex)
        {
            input = null;
            _driverUnavailable = InputDriver.Enabled;
            error = ex.Message;
            return false;
        }
    }

    public string? FarmInputError { get { lock (_botGate) return _input?.FatalError; } }

    public bool FarmDryRun { get { lock (_botGate) return _input?.DryRun == true; } }

    public bool BotRunning
    {
        get { lock (_botGate) return _input != null; }
    }

    public EngineStats Stats
    {
        get
        {
            lock (_botGate)
            {
                return new EngineStats(_capture?.Name ?? "—", _captureFps, State?.AnalysisMs ?? 0,
                    _brain.Phase, _input != null, _input?.DryRun ?? true,
                    _brain.Cycles, _brain.Potions,
                    _input != null ? _clock.Elapsed - _botStarted : _sessionHeld ? _heldAt - _botStarted : TimeSpan.Zero,
                    _brain.Deaths, _brain.AreaStatus,
                    _sessionStarted ? _session.Report(World, _clock.Elapsed) : null);
            }
        }
    }

    /// <summary>Copies the newest frame into <paramref name="target"/>, reusing it when the size matches.</summary>
    public bool TryCopyLatest(ref Bitmap? target, ref long lastSequence)
    {
        lock (_frameGate)
        {
            if (_latest == null || _latest.Sequence == lastSequence)
                return false;
            var f = _latest;
            if (target == null || target.Width != f.Width || target.Height != f.Height)
            {
                target?.Dispose();
                target = new Bitmap(f.Width, f.Height, PixelFormat.Format32bppRgb);
            }
            var bits = target.LockBits(new Rectangle(0, 0, f.Width, f.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            try
            {
                for (int y = 0; y < f.Height; y++)
                    Marshal.Copy(f.Data, y * f.Stride, bits.Scan0 + y * bits.Stride, f.Stride);
            }
            finally
            {
                target.UnlockBits(bits);
            }
            lastSequence = f.Sequence;
            return true;
        }
    }

    internal bool UsesWindowCapture => _capture is WgcCapture;

    internal Bitmap? CopyWindowFrameSince(long requestedAt)
    {
        Interlocked.Exchange(ref _picturesUntil, Stopwatch.GetTimestamp() + Stopwatch.Frequency);
        lock (_frameGate)
        {
            if (!UsesWindowCapture || _latest == null || _latest.CreatedAt < requestedAt)
                return null;
            Bitmap? image = null;
            long sequence = -1;
            try
            {
                TryCopyLatest(ref image, ref sequence);
                return image;
            }
            catch
            {
                image?.Dispose();
                throw;
            }
        }
    }

    /// <summary>Runs <paramref name="work"/> on the newest frame while it is guaranteed alive.</summary>
    public T? WithLatestFrame<T>(Func<Frame, T> work)
    {
        lock (_frameGate)
            return _latest == null ? default : work(_latest);
    }

    /// <summary>
    /// A tick that threw: told without flooding the log (the whole error once, to the log file), every key let go while
    /// the bot can't tell what it is doing (a held walk key would carry the character off), and after half a minute
    /// without a good tick the bot stopped and the user told (Telegram too).
    /// </summary>
    private void TickFailed(Exception ex, TimeSpan now)
    {
        var fault = _tickFaults.Failed(ex, now);
        if (fault.Log != null)
            _log(fault.Log);
        if (fault.Detail)
            Background.Quiet("Analiz hatası", ex);
        lock (_botGate)
        {
            if (_input != null)
            {
                _input.SuspendInput();
                _heldForFaults = true;
            }
        }
        if (fault.GiveUp && BotRunning)
            StopFor($"analiz hatası {TickFaults.GiveUpAfter.TotalSeconds:0} sn boyunca sürdü ({ex.Message})");
    }

    /// <summary>Notes whether memory could be read. A short gap (loading screen, teleport) is
    /// waited out; a long one is reported and stops the bot.</summary>
    /// <returns>True when the bot may act this tick.</returns>
    private bool TrackMemory(bool ok, TimeSpan now)
    {
        if (ok)
        {
            if (_statsFailSince >= TimeSpan.Zero && !_heldForFaults)
            {
                lock (_botGate) _input?.ResumeInput();
            }
            _statsFailSince = TimeSpan.FromDays(-1);
            Volatile.Write(ref _statsOk, true);
            if (_statsWarned)
            {
                _statsWarned = false;
                _log("Oyunun belleği yeniden okunuyor ✓");
            }
            return true;
        }
        if (_statsFailSince < TimeSpan.Zero)
        {
            _statsFailSince = now;
            lock (_botGate)
            {
                _input?.SuspendInput();
                if (_input != null) _input.HoldFront = false;
            }
        }
        if (now - _statsFailSince < TimeSpan.FromSeconds(2))
            return false;
        // Gone for 2 s (not one read missed, which a sale rides out): the sale trip is given up as well.
        if (!_statsWarned)
            lock (_botGate)
                _sellCts?.Cancel();
        Volatile.Write(ref _statsOk, false);
        if (!_statsWarned)
        {
            _statsWarned = true;
            _log("Uyarı: oyunun belleği okunamıyor (" + _memoryStatus + "). Bot bekliyor.");
        }
        if (BotRunning && now - _statsFailSince >= MemoryLostStop)
        {
            const string reason = "oyunun belleği okunamıyor";
            StopBot(reason);
            BotStopped?.Invoke(reason);
            Notify("⏹ Bot durdu: " + reason + (_lastSummary is { } s2 ? "\n" + s2 : ""));
        }
        return false;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        StopBot("bağlantı kapandı");
        StopRecording();
        _playerVideos?.End();
        _stuckVideos?.End(_clock.Elapsed);
        lock (_marketGate)
            if (_market is { Changed: true } market)
                SaveMarket(market, last: true);
        SaveTerrainChanges(World);
        _scanCts?.Cancel();
        _marketCts?.Cancel();
        _fishCts?.Cancel();
        _loginInput?.Dispose();
        _cts.Cancel();
        _capture?.Dispose();
        Background.WaitToEnd(_loop, TimeSpan.FromMilliseconds(1500), "Bot döngüsü");
        lock (_frameGate)
        {
            _latest?.Dispose();
            _latest = null;
        }
        lock (_worldGate)
        {
            _world?.Dispose();
            _world = null;
        }
        _cts.Dispose();
    }
}
