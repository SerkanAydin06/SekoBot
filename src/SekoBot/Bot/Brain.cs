using SekoBot.Config;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// Simple, robust farm loop. Pure logic: takes a <see cref="GameState"/>, returns actions.
///
/// Fighting → attack key held for FightMs (longer while the selected mob is still alive)
/// Looting  → pickup key pressed LootPresses times
/// Turning  → every N cycles (or when no target is left) rotate the camera / walk forward
/// Any time → HP/MP potions with cooldown, stop on critical HP. A low reading must last
///            BarConfirmMs, so one bad frame (loading screen, menu, overlap) is ignored.
/// </summary>
internal sealed partial class Brain
{
    internal Func<GameState?>? ReviveState { get; init; }
    private static readonly TimeSpan Never = TimeSpan.FromDays(-1);
    internal Func<string, bool>? SamePopupOpen { get; init; }
    private TimeSpan _popupSince = Never;
    private string? _timedPopup;
    private TimeSpan _lastTickTime;

    private readonly Func<BotProfile> _profile;

    private int _lootInterval = 350, _reviveInterval = 3000;
    private TimeSpan _phaseSince, _lastLoot, _turnDuration;
    private TimeSpan _lastAttackDown = Never, _lastHpPotion = Never, _lastMpPotion = Never, _lastEsc = Never;
    private TimeSpan _lastReviveClick = Never, _recoverSince = Never;
    private int _reviveTries;
    // When each low-bar condition was first seen; a single bad frame must not trigger anything.
    private TimeSpan _hpLowSince = Never, _mpLowSince = Never;
    private TimeSpan _targetGoneSince = Never, _lastProgress = Never;
    private double _targetHpBest = 1;
    /// <summary>A target HP given up on (stuck or unreachable mob); ignored until the target
    /// changes or its HP does.</summary>
    private double? _ignoredTargetHp;
    private int _reclicks;
    private int _lootPresses, _failedSearches;
    private TaskCompletionSource<bool>? _searchPending;
    private bool _blindFight;

    public Brain(Func<BotProfile> profile) => _profile = profile;

    public BotPhase Phase { get; private set; } = BotPhase.Stopped;
    public int Cycles { get; private set; }
    public int Potions { get; private set; }
    public int Deaths { get; private set; }

    /// <summary>Deaths counted before a restart (an update) added back.</summary>
    public void AddDeaths(int deaths) => Deaths += Math.Max(0, deaths);

    /// <param name="keepCounts">The run goes on (after a break): its counts kept.</param>
    public void Start(TimeSpan now, bool keepCounts = false)
    {
        if (!keepCounts)
        {
            Cycles = Potions = Deaths = 0;
            Detours = NoWayMobs = 0;
        }
        _lastAttackDown = Never;
        _hpLowSince = _mpLowSince = _lastEsc = _popupSince = Never;
        ResetSkills();
        ResetRetreat();
        _nextBreak = Never;
        _random = new Random(Seed(now));
        _failedSearches = 0;
        _blindFight = false;
        if (_profile().NavigateMode)
        {
            ResetNavigation();
            Enter(BotPhase.Setup, now);
            return;
        }
        Enter(_profile().AutoTarget ? BotPhase.Searching : BotPhase.Fighting, now);
    }

    public void Stop() => Phase = BotPhase.Stopped;

    private bool _typingTold;

    private string? _doing;
    /// <summary>What the tick before was spent on.</summary>
    private string _didLast = "";

    /// <summary>What the bot is doing now in words (walking to the area, back to the area, a break…); null: what its phase says.</summary>
    internal string? Doing => Volatile.Read(ref _doing);

    /// <summary>Notes what this tick is spent on (for the status line); always true (used inside conditions).</summary>
    private bool Did(string what)
    {
        Volatile.Write(ref _doing, what);
        return true;
    }

    /// <summary>Potions only, while something else (a trip to the market NPC) drives the character.</summary>
    public IReadOnlyList<BotAction> PotionTick(GameState state)
    {
        var actions = new List<BotAction>();
        if (Phase != BotPhase.Stopped && !state.Dead && !state.Typing)
            // Walking on with mobs after us: kept well up, they are all still there when we arrive.
            Drink(state, _profile(), actions, state.Attackers.Count > 0 || state.Targets.Any(t => t.AttacksMe) ? OnTheWayHp : 0);
        return actions;
    }

    /// <summary>HP potions pressed since the start: the bag's count comes down only later.</summary>
    public int HpPotionsPressed { get; private set; }

    /// <summary>On a trip with mobs after us HP is kept above this.</summary>
    internal const double OnTheWayHp = 0.85;

    /// <summary>The HP and MP potions, when the bars have been low for a moment.</summary>
    /// <param name="least">Drunk below this in any case.</param>
    private void Drink(GameState state, BotProfile p, List<BotAction> actions, double least = 0)
    {
        var now = state.Time;
        var confirm = Ms(Math.Max(0, p.BarConfirmMs));
        double? hp = state.Hp;
        // About to stand still without the bot (an update): HP filled up first, not left at the usual limit.
        double hpBelow = Math.Max(least, WantsQuietFor != null ? Math.Max(p.PotionHpBelow, QuietHp)
            : state.SavePotions ? Math.Min(p.PotionHpBelow, SavingDrinkBelow) : p.PotionHpBelow);
        if (Confirmed(hp < hpBelow, ref _hpLowSince, now, confirm) &&
            now - _lastHpPotion >= Ms(p.PotionCooldownMs))
        {
            actions.Add(new KeyTapAction(p.Keys.HpPotion));
            _lastHpPotion = now;
            Potions++;
            HpPotionsPressed++;
        }
        if (Confirmed(state.Mp < p.PotionMpBelow, ref _mpLowSince, now, confirm) &&
            now - _lastMpPotion >= Ms(p.PotionCooldownMs))
        {
            actions.Add(new KeyTapAction(p.Keys.MpPotion));
            _lastMpPotion = now;
            Potions++;
        }
    }

    public IReadOnlyList<BotAction> Tick(GameState state)
    {
        if (Phase == BotPhase.Stopped)
            return [];

        var p = _profile();
        var now = state.Time;
        var actions = new List<BotAction>();
        _didLast = _doing ?? Phase.ToTurkish();
        _doing = null;
        ForgetReusedDrops(state);
        NoteDropAges(state);
        NoteSlowPick(state, actions);
        LeaveBadDropSpots(state);
        HearGame(state, actions);
        NoteWalking(state);
        MeterTick(state, p, actions);
        _mobDying = NearMobDying(state);
        CheckSecondPickup(state, p, actions);

        // The message window is open (the user writing a message): no key at all, held ones let go.
        if (state.Typing)
        {
            _popupSince = Never;
            if (!_typingTold)
            {
                _typingTold = true;
                actions.Add(new NoteAction("Oyunda mesaj penceresi açık: bot tuşa basmıyor (yazdıkların karışmasın). Pencere kapanınca devam eder."));
            }
            if (p.NavigateMode)
            {
                SetMoves([], p, actions, refresh: false);
                SetAttack(false, p, actions, refresh: false);
                ReleaseTimedKeys(actions);
            }
            return actions;
        }
        if (_typingTold)
        {
            _typingTold = false;
            actions.Add(new NoteAction("Mesaj penceresi kapandı; bot devam ediyor."));
        }

        if (!state.Dead && (state.PopupTarget != null || state.WindowsUnreadable))
        {
            SetMoves([], p, actions, refresh: false);
            SetAttack(false, p, actions, refresh: false);
            ReleaseTimedKeys(actions);
            string? blocker = state.WindowsUnreadable ? null : state.PopupTarget;
            if (_popupSince == Never || _timedPopup != blocker)
            {
                _popupSince = now;
                _timedPopup = blocker;
            }
            if (now - _popupSince >= TimeSpan.FromSeconds(30))
            {
                actions.Add(new StopAction(state.WindowsUnreadable ? "Pencere durumu okunamadı."
                    : $"Açık pencere kapanmadı ({state.PopupTarget}); elle kontrol et."));
                return actions;
            }
            if (!state.WindowsUnreadable && state.PopupTarget is string target && now - _lastEsc >= Ms(3000))
            {
                Keys key = PopupWatch.CloseKey(target, p.Keys);
                actions.Add(new KeyTapAction(key) { StillWanted = () => SamePopupOpen?.Invoke(target) == true });
                actions.Add(new NoteAction($"Açık pencere: {target}. Kapatma tuşu: {key}."));
                _lastEsc = now;
            }
            return actions;
        }
        _popupSince = Never;

        // Dead: wait for "Burada yeniden başla", click it; then heal before fighting again.
        if (p.ReviveOnDeath && state.Dead)
        {
            HandleDeath(state, p, actions);
            return actions;
        }
        if (Phase == BotPhase.Dead)
        {
            actions.Add(new NoteAction("Yeniden doğuldu; can dolduruluyor."));
            BuffsLost();
            Enter(BotPhase.Recovering, now);
            _recoverSince = _revivedAt = now;
        }
        if (_backPending)
        {
            _backPending = false;
            _backAt = now;
        }
        if (Phase == BotPhase.Recovering && !TravelPending(state, p) && Recover(state, p, actions) && Did("Can dolduruluyor"))
            return actions;

        // Low HP never stops the bot: stopping would let the mobs finish us off anyway. Potions
        // now, and if we die anyway the death handling above revives us.
        Drink(state, p, actions);
        UseSlotItem(state, actions);

        // Stunned: nothing can be done until it wears off. Waiting isn't being stuck: the timers
        // that tell "stuck" / "can't reach" are held back (the 6 s pauses seen among attackers).
        if (state.Stunned)
        {
            _movingSince = Never;
            if (_pullWalkSince != Never)
                _pullWalkSince += state.Time - _lastTickTime;
            if (_pullWalkStarted != Never)
                _pullWalkStarted += state.Time - _lastTickTime;
            _lastTickTime = state.Time;
            return actions;
        }
        _lastTickTime = state.Time;

        // Hardly any HP potions and no yang for more: HP comes back by itself before the next fight.
        if (!TravelPending(state, p) && SavingTick(state, p, actions) && Did("🧪 İksir az: can kendiliğinden doluyor"))
            return actions;

        // Few HP potions left: get away from the mobs and stop somewhere quiet.
        if (!TravelPending(state, p) && RetreatTick(state, p, actions) && Did("İksir az: sakin bir yere çekiliniyor"))
            return actions;

        // How the last fight went decides how many are gathered next (also while running away).
        if (p.NavigateMode && p.Attack)
        {
            Joiners.Tick(state.Time, state.Targets, g => g == _pullGroup || _pulled.ContainsKey(g), _didLast);
            LearnPullSize(state, p, actions);
        }

        // HP low with several mobs on us: get away from them for a moment.
        // Gathering behind someone: running away from them is what got the character killed (seen:
        // IMEDUSA06 died twice fleeing alone); it runs to them instead (LootOnly).
        if ((p.Attack || state.Follow == null) && !TravelPending(state, p) && FleeTick(state, p, actions) && Did("Can az: moblardan uzaklaşılıyor"))
            return actions;

        // Bag full with items to throw away: get to a quiet spot (the engine then throws them).
        if (!TravelPending(state, p) && CleanTick(state, p, actions) && Did("🗑 Eşya atmak için sakin bir yere gidiliyor"))
            return actions;

        // Now and then a short break, like a person would.
        if (!TravelPending(state, p) && BreakTick(state, p, actions) && Did("☕ Kısa mola"))
            return actions;

        // Attack off: only what lies on the ground is picked up.
        if (!p.Attack)
        {
            LootOnly(state, p, actions);
            return actions;
        }
        if (_lootOnly)
        {
            _lootOnly = false;
            actions.Add(new NoteAction("Saldırı açıldı: moblara yeniden saldırılıyor."));
        }

        // Just started or revived: the buffs on first, then the fight.
        if (BuffsFirstTick(state, p, actions))
            return actions;

        CastSkills(state, p, actions);

        if (p.NavigateMode)
        {
            Navigate(state, p, actions);
            return actions;
        }

        if (!state.HasTarget)
            _ignoredTargetHp = null;

        switch (Phase)
        {
            case BotPhase.Searching:
                Search(state, p, actions);
                break;
            case BotPhase.Fighting:
                Fight(state, p, actions);
                break;
            case BotPhase.Looting:
                Loot(state, p, actions);
                break;
            case BotPhase.Turning:
                if (now - _phaseSince >= _turnDuration)
                    Enter(NextAfterLoot(p), now);
                break;
        }
        return actions;
    }

    private void Fight(GameState state, BotProfile p, List<BotAction> actions)
    {
        var now = state.Time;
        var elapsed = now - _phaseSince;
        bool targeted = p.AutoTarget && state.TargetHp != null && !_blindFight;

        if (!targeted || p.UseAttackKeyOnTarget)
        {
            // Re-send key-down every second: harmless for the game and restores the
            // attack if the key was released while the game lost focus.
            if (now - _lastAttackDown >= Ms(1000))
            {
                actions.Add(new KeyDownAction(p.Keys.Attack));
                _lastAttackDown = now;
            }
        }

        if (targeted)
        {
            // A clicked mob: the character runs to it and attacks on its own (no Space, which
            // would swing at the air or walk). Keep going until its bar is gone.
            bool gone = Confirmed(!state.HasTarget, ref _targetGoneSince, now, Ms(500));
            if (gone && elapsed >= Ms(800))
            {
                EndFight(p, actions, now);
                return;
            }
            if (state.TargetHp is double targetHp && targetHp < _targetHpBest - 0.005)
            {
                _targetHpBest = targetHp;
                _lastProgress = now;
            }
            // The mob's HP stopped going down: the character isn't hitting it. Click it again.
            if (state.HasTarget && now - _lastProgress >= Ms(p.StallMs))
            {
                if (_reclicks >= 3)
                {
                    // Unreachable/stuck: ignore it and look for mobs.
                    _ignoredTargetHp = state.TargetHp;
                    actions.Add(new NoteAction("Hedefin HP'si düşmüyor; bu hedef bırakıldı, başka mob aranıyor."));
                    EndFight(p, actions, now);
                    return;
                }
                if ((state.TargetSpot ?? state.MobCandidates.Cast<Point?>().FirstOrDefault()) is Point spot &&
                    BotEngine.WorldClickPoint(spot, state.Width, state.Height) is Point targetSpot)
                    actions.Add(new ClickAction(targetSpot));
                _reclicks++;
                _lastProgress = now;
            }
            if (elapsed >= Ms(p.FightMaxMs))
            {
                _ignoredTargetHp = state.HasTarget ? state.TargetHp : null;
                EndFight(p, actions, now);
            }
            return;
        }

        if (elapsed < Ms(p.FightMs))
            return;
        bool targetAlive = state.TargetHp != null && state.HasTarget;
        if (targetAlive && elapsed < Ms(p.FightMaxMs))
            return;
        EndFight(p, actions, now);
    }

    private void EndFight(BotProfile p, List<BotAction> actions, TimeSpan now)
    {
        actions.Add(new KeyUpAction(p.Keys.Attack));
        _lastAttackDown = Never;
        _lootPresses = 0;
        _lastLoot = Never;
        Enter(BotPhase.Looting, now);
    }

    private void Loot(GameState state, BotProfile p, List<BotAction> actions)
    {
        var now = state.Time;
        if (_lootPresses < p.LootPresses)
        {
            if (now - _lastLoot >= Ms(_lootInterval))
            {
                actions.Add(new KeyTapAction(p.Keys.Pickup));
                _lastLoot = now;
                _lootInterval = _random.Next(315, 386);
                _lootPresses++;
            }
            return;
        }
        if (now - _lastLoot < Ms(250))
            return;

        Cycles++;
        // Knowing the selected mob, we know when the area around us is empty.
        bool nothingAround = state.TargetHp != null && !state.HasTarget;
        // With mob search, turning happens when a search finds nothing.
        bool turn = !p.AutoTarget && (nothingAround || (p.RotateEveryCycles > 0 && Cycles % p.RotateEveryCycles == 0));
        bool move = p.MoveEveryCycles > 0 && Cycles % p.MoveEveryCycles == 0;

        _turnDuration = TimeSpan.Zero;
        if (turn)
        {
            actions.Add(new KeyHoldAction(p.Keys.RotateCamera, p.RotateHoldMs));
            _turnDuration += Ms(p.RotateHoldMs + 150);
        }
        if (move)
        {
            actions.Add(new KeyHoldAction(p.Keys.MoveForward, p.MoveHoldMs));
            _turnDuration += Ms(p.MoveHoldMs + 150);
        }
        Enter(turn || move ? BotPhase.Turning : NextAfterLoot(p), now);
    }

    private void HandleDeath(GameState state, BotProfile p, List<BotAction> actions)
    {
        var now = state.Time;
        if (Phase != BotPhase.Dead)
        {
            if (p.NavigateMode)
            {
                SetMoves([], p, actions, refresh: false);
                SetAttack(false, p, actions, refresh: false);
                ReleaseTimedKeys(actions);
                _lastCameraSetup = Never; // set the camera up again once alive
            }
            else
            {
                actions.Add(new KeyUpAction(p.Keys.Attack));
            }
            actions.Add(new NoteAction("Karakter öldü; \"Burada yeniden başla\" bekleniyor."));
            Enter(BotPhase.Dead, now);
            Deaths++;
            _fleeing = false; // its 20 s don't go on after it (seen: "Kaçmak işe yaramadı" right after reviving)
            _lastReviveClick = Never;
            _reviveTries = 0;
        }
        if (state.HoldRevive)
        {
            _lastReviveClick = Never;
            return; // killed by a player still around: waiting (the engine decides)
        }
        if (state.ReviveReady && now - _lastReviveClick >= Ms(_reviveInterval))
        {
            if (state.Width <= 0 || state.Height <= 0)
                return;
            // The town's button tried 3 times: the one we know for sure (never left dead).
            bool town = state.ReviveInTown && _reviveTries < 3;
            var center = town ? ReviveTownButton(state.Width, state.Height) : ReviveHereButton(state.Width, state.Height);
            var spot = BagCleaner.DropClickPoint(center, new Rectangle(0, 0, state.Width, state.Height));
            actions.Add(new ClickAction(spot, Slow: true, StillWanted: ReviveState == null ? null : () =>
                ReviveState() is { Dead: true, ReviveReady: true, HoldRevive: false } live && live.Width == state.Width && live.Height == state.Height));
            actions.Add(new NoteAction(town ? "\"Şehirde yeniden başla\" tıklandı." : _reviveTries == 0
                ? "\"Burada yeniden başla\" tıklandı."
                : $"Hâlâ ölü; \"Burada yeniden başla\" tekrar tıklandı ({_reviveTries + 1}. deneme)."));
            _lastReviveClick = now;
            _reviveInterval = _random.Next(3000, 3301);
            _reviveTries++;
        }
    }

    /// <summary>Where "Burada yeniden başla" is on the death window (client pixels; measured on
    /// a 1920×1080 screenshot, the window scales with the screen).</summary>
    internal static Point ReviveHereButton(int width, int height) => new(width / 2, (int)(height * 0.144));

    /// <summary>"Şehirde yeniden başla", right under it (as GÖRÜNTÜ mode measured the two buttons).</summary>
    internal static Point ReviveTownButton(int width, int height) => new(width / 2, (int)(height * 0.225));

    /// <summary>Right after reviving: drink HP potions up to ReviveHealTo before fighting again.</summary>
    /// <returns>True while still healing (nothing else should happen this tick).</returns>
    private bool Recover(GameState state, BotProfile p, List<BotAction> actions)
    {
        var now = state.Time;
        var waited = now - _recoverSince;
        // Mobs hitting us while we wait for HP: fought back at once — waiting under their blows only got the
        // character killed again and again where the mobs are aggressive (seen). Potions go on as in a fight.
        bool attacked = state.Attackers.Count > 0 || state.Targets.Any(t => t.AttacksMe);
        bool done = attacked || (state.Hp is double hp
            ? hp >= p.ReviveHealTo || waited >= Ms(Last(state) ? Math.Max(LastRestMs, p.ReviveHealMaxMs) : p.ReviveHealMaxMs)
            : waited >= Ms(5000)); // HP bar unknown: just give it a moment
        if (done)
        {
            actions.Add(new NoteAction(attacked ? "Can dolmadan saldırı geldi; beklemeden karşılık veriliyor." : "Can doldu; avlanmaya devam."));
            if (p.NavigateMode)
                Enter(BotPhase.Searching, now);
            else
                Enter(p.AutoTarget ? BotPhase.Searching : BotPhase.Fighting, now);
            return false;
        }
        if (state.Hp is not null && now - _lastHpPotion >= Ms(p.PotionCooldownMs))
        {
            actions.Add(new KeyTapAction(p.Keys.HpPotion));
            _lastHpPotion = now;
            Potions++;
            HpPotionsPressed++;
        }
        return true;
    }

    /// <summary>A selected mob that is alive and not one we already gave up on.</summary>
    private bool RealTarget(GameState state) =>
        state.HasTarget && !(_ignoredTargetHp is double ignored && Math.Abs(state.TargetHp!.Value - ignored) < 0.02);

    private static BotPhase NextAfterLoot(BotProfile p) => p.AutoTarget ? BotPhase.Searching : BotPhase.Fighting;

    /// <summary>
    /// Wait for the camera to settle and moving things (mobs) to show up, then ask the input
    /// worker to click them. Retries with fresh candidates; turns the camera when nothing works.
    /// </summary>
    private void Search(GameState state, BotProfile p, List<BotAction> actions)
    {
        var now = state.Time;
        if (RealTarget(state))
        {
            _failedSearches = 0;
            _blindFight = false;
            Enter(BotPhase.Fighting, now);
            Fight(state, p, actions);
            return;
        }
        if (_searchPending != null)
        {
            if (!_searchPending.Ended()) return;
            _searchPending = null;
            return; // The next perception tick supplies a frame taken after completion.
        }
        if (now - _phaseSince >= Ms(600) && now - _phaseSince < Ms(p.SearchTimeoutMs) && state.MobCandidates.Count > 0)
        {
            var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _searchPending = pending;
            var spot = state.MobCandidates[0];
            actions.Add(new FindTargetAction(spot) { Completion = pending,
                StillWanted = () => ReferenceEquals(Volatile.Read(ref _searchPending), pending)
                    && (LatestState == null || LatestState() is { Dead: false, Typing: false, PopupTarget: null, WindowsUnreadable: false } live
                        && !RealTarget(live) && live.MobCandidates.Contains(spot)) });
            return;
        }
        if (now - _phaseSince < Ms(p.SearchTimeoutMs))
            return;

        // Memory doesn't say whether something is selected: attack blindly once.
        if (state.TargetHp == null)
        {
            _blindFight = true;
            Enter(BotPhase.Fighting, now);
            return;
        }
        // Nothing here: look around twice, then walk somewhere else. No attacking the air.
        _failedSearches++;
        if (_failedSearches >= 3)
        {
            _failedSearches = 0;
            actions.Add(new KeyHoldAction(p.Keys.MoveForward, p.MoveHoldMs));
            _turnDuration = Ms(p.MoveHoldMs + 300);
        }
        else
        {
            actions.Add(new KeyHoldAction(p.Keys.RotateCamera, p.RotateHoldMs));
            _turnDuration = Ms(p.RotateHoldMs + 150);
        }
        Enter(BotPhase.Turning, now);
    }

    /// <summary>True once <paramref name="condition"/> has held without interruption for <paramref name="needed"/>.
    /// A missing reading (null → false) resets it.</summary>
    private static bool Confirmed(bool condition, ref TimeSpan since, TimeSpan now, TimeSpan needed)
    {
        if (!condition)
        {
            since = Never;
            return false;
        }
        if (since == Never)
            since = now;
        return now - since >= needed;
    }

    private static TimeSpan Ms(double milliseconds) => TimeSpan.FromMilliseconds(milliseconds);

    private void Enter(BotPhase phase, TimeSpan now)
    {
        _searchPending = null;
        if (phase == BotPhase.Fighting)
        {
            _targetGoneSince = Never;
            _lastProgress = now;
            _targetHpBest = 1.01;
            _reclicks = 0;
        }
        if (phase == BotPhase.Looting)
            _blindFight = false;
        Phase = phase;
        _phaseSince = now;
    }

    /// <summary>A seed of its own for each SekoBot: two bots started a few seconds apart got nearly the same
    /// numbers from nearby seeds (seen: both took their break in the same second).</summary>
    internal static int Seed(TimeSpan now, int instance = 0)
    {
        ulong z = (ulong)now.Ticks + (ulong)(instance == 0 ? Instance.Number : instance) * 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return (int)((z ^ (z >> 31)) & int.MaxValue);
    }
}
