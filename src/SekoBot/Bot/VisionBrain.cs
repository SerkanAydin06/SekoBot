using SekoBot.Config;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>What the picture shows this tick: the bars (in <paramref name="State"/>), the mobs and items by their names,
/// and how far the ground slid in the last second (null: not known); whether the chat said the bag is full lately.</summary>
internal sealed record VisionView(GameState State, IReadOnlyList<ScreenMob> Mobs, IReadOnlyList<ScreenItem> Items, double? Slide,
    bool BagFull = false, DeathWindow Death = DeathWindow.None, Point? Popup = null, MapFix? Map = null,
    IReadOnlyList<ScreenSlot>? Skills = null, bool Leafy = false, bool Inventory = false, int? HpNow = null, int? HpMost = null,
    bool KeysHeldBack = false, IReadOnlyList<float[]?>? BuffRow = null);

/// <summary>Where the character is by the little map (its pixels; x east, y south), when that was read, and the farm
/// area's middle (where the bot first started there; kept in a file).</summary>
internal sealed record MapFix(int X, int Y, TimeSpan At, Point Home = default);

/// <summary>A skill slot (F1–F5) by the picture: a skill in it, it can be used now (its picture not dark), its buff
/// shows at the top left (null: not known), its picture when last seen ready (null: not yet).</summary>
internal readonly record struct ScreenSlot(bool Filled, bool Ready, bool? Buffed, float[]? Icon = null);

/// <summary>
/// Farming from the picture alone (no memory): the user's test of playing only by what is on screen.
/// <list type="bullet">
/// <item>The nearest mob by its name is walked to with the direction keys (the camera follows the character: it
/// stands in the middle, the mob's way is where its name is), and only next to it the attack key is held (the user:
/// "mobun yanına kadar gidip ondan sonra saldırması; yakında mob yok ise atak yapmayacak"). The mouse is never used
/// (the user: "mob seçmek ya da eşya toplamak için mouse kullanmıcaz").</item>
/// <item>Before farming the camera is set as in memory play: the "camera up" key (G) held, then the zoom-out key (F)
/// (the user: "kamerayı da ayarlamalı farma başlamadan önce g ve f tuşlarına basılı tutarak").</item>
/// <item>HP / MP potions by the character's own bars; the skills by the keys and timers set for them.</item>
/// <item>After a kill: the pickup key, then the items lying near by their names are walked to with the direction keys
/// and taken with the pickup key next to them. One still lying there after a few presses (someone else's, the bag
/// full) is left a while.</item>
/// <item>Stuck: the ground doesn't slide while the character should walk (the target's bar doesn't go down
/// either): it steps back and turns.</item>
/// <item>Dead (the game's death window on screen): "Burada yeniden başla" clicked once it can be (right after dying it
/// can't a while), then waited till the HP bar is full before farming on (the user: "burada kalkıp farma devam edecek,
/// canı dolduktan sonra").</item>
/// <item>The little map (top right): where the character is (its ground sliding), the farm area kept, mobs off screen
/// walked to (its green dots).</item>
/// <item>The skill bar: buffs pressed when their picture is gone from the top left, attack skills in fights, each only
/// when its slot isn't dark.</item>
/// <item>Groups: mobs touched one by one till several follow, then all hit together.</item>
/// </list>
/// No bag, selling or player watch: those need memory.
/// </summary>
internal sealed partial class VisionBrain(Func<BotProfile> profile)
{
    /// <summary>A target whose bar doesn't go down this long is given up (can't be reached).</summary>
    internal static readonly TimeSpan GiveUpTarget = TimeSpan.FromSeconds(10);
    /// <summary>The HP bar empty this long: dead.</summary>
    internal static readonly TimeSpan DeadAfter = TimeSpan.FromSeconds(2);
    /// <summary>The ground still this long while it should walk: stuck.</summary>
    internal static readonly TimeSpan StuckAfter = TimeSpan.FromSeconds(4);
    /// <summary>Items farther from the character than this (of the height) aren't gone for.</summary>
    internal const double ItemReach = 0.3;
    /// <summary>A mob this near (of the height) is hit: the walking stops, the attack key is held.</summary>
    internal const double AttackReach = 0.08;
    /// <summary>Next to a mob this long hitting it, no target bar showing: it is left a while.</summary>
    internal static readonly TimeSpan NoBarMost = TimeSpan.FromSeconds(9);
    /// <summary>
    /// An item this near where the character stands (of the height): the pickup key is pressed. Small: the item
    /// right under the character (the user: "eşyayı tam ortaya getirmesi lazım ki z ile alabilsin").
    /// </summary>
    internal const double PickReach = 0.02; // the user: "iyice yaklaşsın öyle alsın z ile" (was 0.04)
    /// <summary>Two presses from <see cref="PickReach"/> didn't take it: tried from this near.</summary>
    internal const double PickReachClose = 0.014;
    /// <summary>The pickup key takes what lies this near the character too (seen: one 30 px off taken with the one at 15 px,
    /// one 75 px off taken with a yang at 13 px).</summary>
    internal const double JunkRadius = 0.1;
    /// <summary>A junk item lying by the wanted one: stood this far past the wanted one, on its side away from the junk
    /// (of the height), so the pickup key finds the wanted one nearest.</summary>
    internal const double SideStep = 0.015;
    /// <summary>The pickup key takes from this far (of the height; seen taking from 75 px): pressed on the way in once the
    /// item is this near and nothing to be left lies as near (the user: "gidip geliyor alamıyor, ben z ye bastım aldı").</summary>
    internal const double PressNear = 0.05;
    /// <summary>Walking to an item: the key pressed on the way from this near (of the height). From 40 – 50 px the game
    /// took junk lying unseen under other names (2026-12-10 night: 11 of 44 items picked were to be thrown; the user
    /// agreed to press from nearer).</summary>
    internal const double EarlyPress = 0.03;
    /// <summary>A junk item this near the wanted one (of the height) makes it gone to from its own side and its name
    /// clicked. Was 0.06: the game's key took junk 50 – 60 px off the yang stood on (2026-12-10: 252 of 711 items picked
    /// a night were to be thrown; a bow 52 px under the yang taken first, seen in the recording).</summary>
    internal const double JunkBy = 0.08;
    /// <summary>Another name this near (of the height) lies over the item's: what lies under them can't be seen, so the
    /// wanted one's name clicked, not Z pressed (the user 2026-12-12; that night four piles of yang, a junk sword under
    /// them, Z took the sword). Two names apart (30 px) stay taken with Z (the user 2026-12-10).</summary>
    internal const double PileBy = 0.02;
    /// <summary>Yang only this near the character (of the height) is gone for: taken in passing, never walked after (the
    /// user 2026-12-12: "yangı denk geldiğinde alsın, uğraşmasın"; walking to and fro for yang, a big axe to be sold
    /// missed meanwhile). Other items first.</summary>
    internal const double YangReach = 0.08;
    /// <summary>A Metin stone's bar gone this long while hitting it: then only broken (its HP low when last seen), else
    /// lost a moment (misread, its name under the mobs': the user 2026-12-12 "kesildi zannediyor ve bırakıyor").</summary>
    internal static readonly TimeSpan MetinBarGoneWait = TimeSpan.FromSeconds(1.5);
    /// <summary>A stone's bar last seen at most this full when it went: broken.</summary>
    internal const double MetinBrokenBelow = 0.2;

    /// <summary>Names piled on the item's (<see cref="PileBy"/>): one more may lie hidden under them.</summary>
    /// <remarks>Never a yang (the user 2026-12-12: "üst üste yanglar var, mouse ile tıklayarak alıyor; ne gerek var, hepsi
    /// yang, git topla"): taken with Z.</remarks>
    internal static bool Piled(ScreenItem it, IEnumerable<ScreenItem> items, int h) =>
        !IsYang(it) && items.Any(i => i.Spot != it.Spot && Distance(i.Spot, it.Spot) <= h * PileBy);
    /// <summary>A wanted item with junk by it this near (of the height): the character stopped and its name clicked
    /// (the user: "dip dibe olursa direk mouse ile doğru itemi tıklasa, ama hareketi bırakıp tıklaması lazım").</summary>
    internal const double ClickNear = 0.2;
    /// <summary>Stood still this long before the click (a click while walking went to wrong places).</summary>
    internal static readonly TimeSpan StopBeforeClick = TimeSpan.FromMilliseconds(350);
    /// <summary>An item's name clicked only once it has stood still this long on screen.</summary>
    internal static readonly TimeSpan LabelStillFor = TimeSpan.FromMilliseconds(250);
    private Point? _clickSpotWas;
    /// <summary>A followed item's name read anew waited for this long at most.</summary>
    internal static readonly TimeSpan UnreadWaitMost = TimeSpan.FromSeconds(4);
    private TimeSpan? _unreadSince;
    /// <summary>Stood by a wanted item this long at most for the names by it to be read before its name is clicked.</summary>
    internal static readonly TimeSpan ReadHoldMost = TimeSpan.FromMilliseconds(1500);
    private TimeSpan? _readHoldSince;
    private TimeSpan _labelMovedAt;
    /// <summary>After a click the item's name covered this long more (no point of it to click again): the item left.</summary>
    internal static readonly TimeSpan ClickCoveredMost = TimeSpan.FromMilliseconds(1500);
    /// <summary>Nearer than this to the item: at most <see cref="ItemNearMost"/> spent there.</summary>
    internal const double StepReach = 0.08;
    /// <summary>An item not reached in this long is left a while.</summary>
    internal static readonly TimeSpan ItemWalkMost = TimeSpan.FromSeconds(10);
    /// <summary>Near an item this long and not taken: left.</summary>
    internal static readonly TimeSpan ItemNearMost = TimeSpan.FromSeconds(5);
    /// <summary>The same for an important item (its name read): longer.</summary>
    internal static readonly TimeSpan ImportantWalkMost = TimeSpan.FromSeconds(25), ImportantNearMost = TimeSpan.FromSeconds(8);
    /// <summary>The same for yang: short (the user 2026-12-12: "arada kalan yangları almaya uğraşmasın, hemen alabildiğini
    /// alsın, alamıyorsa boşa uğraşmasın devam etsin farma").</summary>
    internal static readonly TimeSpan YangWalkMost = TimeSpan.FromSeconds(4), YangNearMost = TimeSpan.FromSeconds(2);
    private TimeSpan _bagFullImportantToldAt = TimeSpan.FromDays(-1);
    private TimeSpan? _itemNearSince;
    /// <summary>The last press of the pickup key at an item: when, how far from it (to learn the reach).</summary>
    private TimeSpan _pickedAt = Never;
    private Point _pickedOff;
    /// <summary>A mob not reached in this long is left a while.</summary>
    internal static readonly TimeSpan ReachMost = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Never = TimeSpan.FromDays(-1);

    public BotPhase Phase { get; private set; } = BotPhase.Stopped;
    public int Kills { get; private set; }
    public int Deaths { get; private set; }

    /// <summary>A new run: the mobs killed and the deaths counted from 0.</summary>
    public void ResetCounts() => (Kills, Deaths) = (0, 0);

    /// <summary>The counts kept on disk before a restart of its own (an update) added back.</summary>
    public void AddCounts(int kills, int deaths) => (Kills, Deaths) = (Kills + Math.Max(0, kills), Deaths + Math.Max(0, deaths));

    /// <summary>Back up after dying: the HP bar this full, or this long, before farming on.</summary>
    internal const double FullHp = 0.95;
    /// <summary>Back up: the HP read full this long, and this long at least after coming back, before fighting on.</summary>
    internal static readonly TimeSpan FullFor = TimeSpan.FromSeconds(2), ReviveLeast = TimeSpan.FromSeconds(5);
    private TimeSpan? _fullSince;
    /// <summary>Back up the HP doesn't fill by itself (seen: 2/1196 after "Burada yeniden başla"): HP potions until
    /// full, not attacking meanwhile; waited for at most this.</summary>
    internal static readonly TimeSpan RecoverMost = TimeSpan.FromSeconds(60);
    /// <summary>The HP the character window (C) showed, set by the engine when it read it (-1: not read yet).</summary>
    private int _windowHp = -1;
    public void CharacterHp(int hp) => Volatile.Write(ref _windowHp, hp);
    /// <summary>Back up: C and I looked at once while the HP fills; the HP checked on C when the bar says full.</summary>
    private bool _reviveLooked, _windowLow;
    private enum HpCheck { None, Asked, Done }
    /// <summary>The C window's HP read lower than the full bar this many times in a row: the bar believed (seen: 1.736
    /// read 736, C pressed every few seconds for a minute).</summary>
    private int _windowLowTimes;
    private const int WindowLowMost = 2;
    /// <summary>The death window seen this long before the character is taken for dead (seen: one picture taken for it
    /// while farming, the death told and the HP filled for a minute).</summary>
    internal static readonly TimeSpan DeathWindowSeen = TimeSpan.FromSeconds(1);
    private TimeSpan? _deathWindowSince;
    private HpCheck _hpCheck;

    /// <summary>On the way (to the seller or back to the farm area), set by the engine.</summary>
    public bool OnRoad { get; set; }
    private int _mobsNow;
    private TimeSpan _backUpAt = Never;
    /// <summary>
    /// This death: "Şehirde yeniden başla" clicked, not "Burada yeniden başla". Never now (the user 2026-12-13: "hiç bi
    /// şekilde şehirde başlamayacak"): the town's spot is over the river from the roads, the bot got stuck there and
    /// never got back to the farm area. (Before: dead on the way among 8+ mobs, or again within 3 minutes.)
    /// </summary>
    private readonly bool _toTown = false;
    /// <summary>Came back up in the town: true once (the engine then finds the way again from there).</summary>
    private bool _backInTown;
    public bool TakeBackInTown()
    {
        bool was = _backInTown;
        _backInTown = false;
        return was;
    }
    private TimeSpan _hpCheckAt;
    /// <summary>The most HP last read over the bar (the C window shows only what it has).</summary>
    private int? _hpMost;
    /// <summary>Between two buff skills after coming back up (each cast has its moment).</summary>
    internal static readonly TimeSpan BuffGap = TimeSpan.FromMilliseconds(1500);
    /// <summary>The buff skills still to press after coming back up (their slots), and when the next one is.</summary>
    private readonly Queue<int> _buffs = new();
    private TimeSpan _buffAt;

    /// <summary>After coming back up: the HP filled first, then the buffs (none: farming as ever).</summary>
    private enum Revived { No, Filling, Buffing }
    private Revived _revived;
    /// <summary>The HP last tick and when it last went down (hit): hit while filling, the mob hitting is fought.</summary>
    private double? _lastHp;
    private TimeSpan _hitAt = Never;
    private bool _toldHit;
    /// <summary>Hit this lately: fought back (also while the HP fills or the buffs wait).</summary>
    internal static readonly TimeSpan HitLately = TimeSpan.FromSeconds(4);
    /// <summary>A window over the play: its close button clicked again no sooner than this.</summary>
    private TimeSpan _nextPopupClick;
    private bool _dead;
    /// <summary>Dead now (by the screen), till back up.</summary>
    public bool Dead => _dead;
    /// <summary>Fighting now (hit lately, a target, the attack held): a stop asked waits for it to end.</summary>
    public bool InFight { get; private set; }
    /// <summary>Dead by the HP bar this long with no death window: something else is wrong, the bot stops.</summary>
    internal static readonly TimeSpan DeadWindowMost = TimeSpan.FromMinutes(2);

    private void Died(TimeSpan now, List<BotAction> actions, string note)
    {
        _dead = true;
        Deaths++;
        if (LookBusy)
        {
            // The bot's windows closed (Esc closes them all).
            actions.Add(new KeyTapAction(profile().Keys.CloseWindow));
            _lookSteps.Clear();
            _lookOpen = null;
        }
        _expStep = 0;
        PullAfterDeath(now, actions);
        _goal = null;
        _barSeen = false;
        _lastItem = null;
        _nextRevive = now;
        Enter(BotPhase.Dead, now);
        actions.Add(new NoteAction(note));
    }
    private TimeSpan _nextRevive, _recoverSince;

    private bool _attackHeld;
    private TimeSpan _since, _hpPotionAt = Never, _mpPotionAt = Never, _nextPickup, _itemSince, _nextRoam, _targetLowAt;
    private TimeSpan? _emptySince, _noBarsSince, _stillSince;
    private double _targetLow;
    private int _pickupTaps, _roams, _itemTries;
    /// <summary>Since when the character stands to click a crowded item (null: not yet stopped for it).</summary>
    private TimeSpan? _clickStop;
    /// <summary>Stopped to click an item's name, or the game walking there after the click: no skill pressed till then
    /// (a skill cast stops the game's walk).</summary>
    private TimeSpan _clickQuiet = TimeSpan.MinValue;
    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
    private Point? _lastItem;
    /// <summary>The followed item's name and whether it is an important one.</summary>
    private string? _lastItemName;
    private bool _lastItemImportant;
    /// <summary>Where the followed item lies on the ground (over its name).</summary>
    private Point _lastLies;
    /// <summary>When the item walked to was lost from sight (not taken) lately.</summary>
    private readonly List<TimeSpan> _itemSwitches = [];
    internal static readonly TimeSpan SwitchWindow = TimeSpan.FromSeconds(15);
    internal const int SwitchesMost = 3;
    /// <summary>The target's bar was showing (its going: killed).</summary>
    private bool _barSeen;
    private TimeSpan[] _skillAt = [];
    /// <summary>Mobs given up lately (their spot) and items left a while: not tried again at once.</summary>
    private readonly List<(Point Spot, TimeSpan Until)> _triedMobs = [], _leftItems = [];

    /// <summary>The camera set at the start: until then nothing else is done (null: still to press).</summary>
    private TimeSpan? _setupUntil;

    /// <summary>The windows looked at and the buffs pressed before farming (the bot; most tests farm at once).</summary>
    internal bool LookAtStart { get; init; }
    /// <summary>When the bot was started.</summary>
    private TimeSpan _startedAt;

    public void Start(TimeSpan now)
    {
        Phase = BotPhase.Setup;
        _setupUntil = null;
        _since = now;
        _attackHeld = _barSeen = false;
        _lastItem = null;
        _pickupTaps = 3; // the taps after a kill: none before one
        _emptySince = _noBarsSince = _stillSince = _nearSince = null;
        _goal = null;
        _moves.Clear();
        _triedMobs.Clear();
        _leftItems.Clear();
        _wanted.Clear();
        _seeking = null;
        // The skills: each at once, then by its timer.
        _skillAt = new TimeSpan[profile().Keys.Skills.Length];
        Array.Fill(_skillAt, now);
        ResetArea();
        ResetSkills();
        ResetPull();
        ResetLook(now);
        _clickQuiet = TimeSpan.MinValue;
        _start = LookAtStart ? StartStep.Look : StartStep.Done;
        _startedAt = now;
    }

    public void Stop()
    {
        Phase = BotPhase.Stopped;
        _trip = null;
    }

    /// <summary>The direction keys held now.</summary>
    private readonly HashSet<Keys> _moves = [];
    /// <summary>The mob being walked to / hit (its body on screen last tick), since when, since when next to it.</summary>
    private Point? _goal;
    private TimeSpan _goalSince, _goalSeenAt;
    private TimeSpan? _nearSince;
    private bool _goalHadBar;

    public List<BotAction> Tick(VisionView view)
    {
        _mobsNow = view.Mobs.Count;
        var (expStep, expAt) = (_expStep, _expAt);
        var actions = TickCore(view);
        // The EXP's look begun (C pressed) and this tick taken by something else (a trip began: the window stayed open,
        // the watcher let it be while "looking"; 2026-12-14 the C window lay open over the play the whole way): ended.
        if (_expStep > 0 && _expStep == expStep && _expAt == expAt)
            ExpPeek(view, view.State.Time, profile(), actions, 1);
        WatchIdle(view, actions);
        return actions;
    }

    /// <summary>Since when nothing was done (no key held or pressed, no click) while farming; told once a stretch.</summary>
    private TimeSpan? _idleSince;
    private bool _idleTold;
    private TimeSpan _idleSeenAt;
    internal static readonly TimeSpan IdleTell = TimeSpan.FromSeconds(8);

    /// <summary>Standing still a while with nothing to do (only the camera turned, a step now and then: looking round):
    /// why told (seen standing 20 s with mobs at the screen's edge, nothing in the log to tell why).</summary>
    private void WatchIdle(VisionView view, List<BotAction> actions)
    {
        var now = view.State.Time;
        // Not looked at a while (the engine busy with a window, the bag): that time not counted as standing.
        bool gap = now - _idleSeenAt > TimeSpan.FromSeconds(2);
        _idleSeenAt = now;
        bool busy = gap || _moves.Count > 0 || _attackHeld || actions.Any(a => a is not NoteAction and not ShotAction and not KeyHoldAction)
                    || Phase == BotPhase.Stopped || OnBreak || _dead || _start != StartStep.Done || _trip != null;
        if (busy)
        {
            (_idleSince, _idleTold) = (null, false);
            return;
        }
        _idleSince ??= now;
        if (_idleTold || now - _idleSince.Value < IdleTell)
            return;
        _idleTold = true;
        var p = profile();
        int h = view.State.Height;
        var me = Feet(view.State);
        int inside = view.Mobs.Count(m => InArea(m.Body, view, p));
        int go = Gatherable(view, me, h, now, p, any: true).Count();
        string why = HoldPull ? "çanta/gezi sırası bekleniyor (mob toplanmıyor)"
            : view.KeysHeldBack ? "tuşlar oyuna gitmiyor (oyun önde değil)"
            : view.Mobs.Count == 0 ? "ekranda mob yok"
            : go == 0 ? $"ekrandaki {view.Mobs.Count} mobun hiçbirine gidilemiyor ({inside} tanesi alanın içinde)"
            : $"{go} moba gidilebilirken";
        actions.Add(new NoteAction($"🔍 {(now - _idleSince.Value).TotalSeconds:0} sn boş duruldu (yalnız etrafa bakıldı): {why} · aşama {Phase}"
            + (view.Map is null ? " · küçük harita okunmuyor" : "") + (_lastItem != null ? " · bir eşya bekleniyor" : "") + "."));
    }

    private List<BotAction> TickCore(VisionView view)
    {
        var p = profile();
        view = WithoutMetins(LeaveDumped(view), p);
        var state = view.State;
        var now = state.Time;
        var actions = new List<BotAction>();
        if (Phase == BotPhase.Stopped)
            return actions;
        _now = now;
        Waiting = false;
        // The keys held back (the game not in front): standing still is no catch.
        if (view.KeysHeldBack)
        {
            _stillSince = null;
            _keysHeldSince = _leafySince = null;
            _movedFix = null;
        }
        if (_forgetBadSpots)
        {
            _forgetBadSpots = false;
            _badSpots.Clear();
        }
        Learn(view);
        NoteSeen(view);
        NoteMobs(view, now);
        Census(view, now, p, actions);
        if (view.Death == DeathWindow.None)
            _deathWindowSince = null;
        else
            _deathWindowSince ??= now;
        // Seen a moment only: nothing done till it is sure (one picture taken for it while farming).
        if (view.Death != DeathWindow.None && !_dead && now - _deathWindowSince < DeathWindowSeen)
        {
            Release(actions, p);
            return actions;
        }
        if (view.Death != DeathWindow.None)
        {
            _emptySince = now; // dead a while longer: the stop after minutes counted from the window
            Release(actions, p);
            if (!_dead)
                Died(now, actions, "💀 Karakter öldü (ekranda ölüm penceresi); \"Burada yeniden başla\" basılabilir olunca basılacak.");
            // The town's button can be clicked at once (its writing white); the one here only once it turns white.
            if ((_toTown || view.Death == DeathWindow.Ready) && now >= _nextRevive)
            {
                actions.Add(new ClickAction(_toTown ? ScreenDeath.TownButton(state.Width, state.Height) : ScreenDeath.HereButton(state.Width, state.Height)));
                _nextRevive = now + TimeSpan.FromSeconds(3);
            }
            return actions;
        }
        // A window the game opened over the play (an ad): closed with its X (nothing else of it clicked).
        if (view.Popup is Point close)
        {
            Release(actions, p);
            if (now >= _nextPopupClick)
            {
                actions.Add(new NoteAction("🪟 Oyun ekrana bir pencere açtı; sağ üstteki X düğmesiyle kapatılıyor."));
                actions.Add(new ClickAction(close));
                _nextPopupClick = now + TimeSpan.FromSeconds(3);
            }
            return actions;
        }
        if (Phase == BotPhase.Setup)
        {
            if (_setupUntil == null)
            {
                actions.Add(new NoteAction("📷 Kamera ayarlanıyor: yukarıdan ve en uzaktan bakacak (G, sonra F basılı)."));
                actions.Add(new KeyHoldAction(p.Keys.CameraTop, p.CameraSetupHoldMs));
                actions.Add(new KeyHoldAction(p.Keys.ZoomOut, p.CameraSetupHoldMs));
                _setupUntil = now + TimeSpan.FromMilliseconds(2 * p.CameraSetupHoldMs + 600);
            }
            if (now < _setupUntil)
                return actions;
            Enter(BotPhase.Searching, now);
        }
        _triedMobs.RemoveAll(t => t.Until <= now);
        _leftItems.RemoveAll(t => t.Until <= now);
        lock (_noRoomNames)
            foreach (var n in _noRoomNames.Where(e => e.Value <= now).Select(e => e.Key).ToList())
                _noRoomNames.Remove(n);

        // A window the bot opened (it may cover the bars): its look finished first.
        // Dying while a window is looked at: not waited for (the death seen below closes the windows).
        bool emptyNow = view.HpNow is int shown ? shown <= 0 : state.Hp is <= 0.005;
        if (LookBusy && !emptyNow)
        {
            // Hit while the windows are looked at: they are closed and the mob fought; the potions go on meanwhile
            // (2026-12-13 04:13: C and I looked at among the bears after an update, the HP from full to 0 in 18 s,
            // no potion drunk, the windows left open).
            bool lookHit = false;
            if (_revived != Revived.Filling && state.Hp is double lookHp)
            {
                if (_lastHp is double before && lookHp < before - 0.02)
                    _hitAt = now;
                _lastHp = lookHp;
                lookHit = now - _hitAt < HitLately;
            }
            if (Look(view, now, p, actions, hit: lookHit))
            {
                if (state.Hp is double fillHp)
                    Potions(state, fillHp, p, actions, filling: _revived == Revived.Filling && (fillHp < FullHp || _windowLow));
                return actions;
            }
        }
        // No HP bar on screen (a window over it, loading): nothing is done.
        if (state.Hp is not double hp)
        {
            _noBarsSince ??= now;
            Release(actions, p);
            if (now - _noBarsSince > TimeSpan.FromSeconds(10))
                actions.Add(new NoteAction("👁 Can barı ekranda bulunamıyor (önünde bir pencere olabilir); bekleniyor."));
            return actions;
        }
        _noBarsSince = null;

        // Dead: the HP bar empty a moment (not one frame of a hit). The game shows its death window only once
        // "Burada yeniden başla" can be clicked (seen: ~15 s after dying): waited for, nothing else done.
        if (view.HpMost is int most)
            _hpMost = most;
        // Dead: the number over the bar 0 (2/1196 is alive: what "Burada yeniden başla" gives, it was taken for dead
        // and no potion drunk); not read: the bar empty.
        if (view.HpNow is int points ? points <= 0 : hp <= 0.005)
        {
            _emptySince ??= now;
            if (now - _emptySince >= DeadAfter)
            {
                Release(actions, p);
                if (!_dead)
                    Died(now, actions, "💀 Karakter öldü (can barı boş); ölüm penceresi bekleniyor, açılınca burada yeniden başlanacak.");
                if (now - _emptySince >= DeadWindowMost)
                    actions.Add(new StopAction($"ekrana göre karakter öldü ama {DeadWindowMost.TotalMinutes:0} dakikada ölüm penceresi çıkmadı"));
            }
            return actions;
        }
        _emptySince = null;
        // Back up (the death window gone, the HP bar not empty): the HP filled before farming on.
        if (_dead)
        {
            _dead = false;
            _recoverSince = now;
            _revived = Revived.Filling;
            (_reviveLooked, _windowLow, _hpCheck, _windowLowTimes) = (false, false, HpCheck.None, 0);
            _fullSince = null;
            _lastHp = null;
            _hitAt = Never;
            _toldHit = false;
            Enter(BotPhase.Recovering, now);
            _backUpAt = now;
            _backInTown = _toTown;
            actions.Add(new NoteAction(_toTown
                ? "💀 Şehirde yeniden başlandı; can dolunca farm alanına dönülecek."
                : "💀 Burada yeniden başlandı; can iksiriyle can dolduruluyor."));
        }
        // Hit: the HP went down since the last look.
        if (_lastHp is double was && hp < was - 0.02)
            _hitAt = now;
        _lastHp = hp;
        bool hit = now - _hitAt < HitLately;
        MetinFirst(view, now, p, hit, actions);
        InFight = hit || state.HasTarget || _attackHeld || Phase == BotPhase.Fighting;

        Potions(state, hp, p, actions, filling: _revived == Revived.Filling && (hp < FullHp || _windowLow));
        if (_revived == Revived.Filling)
        {
            // Full only when read full a while, and not at once (2026-12-09 23:03: read 96% the moment it was back up,
            // the game gives next to no HP then: it fought on, died again 7 s later, never walked off).
            if (hp < FullHp)
                _fullSince = null;
            else
                _fullSince ??= now;
            bool full = _fullSince is { } fullFrom && now - fullFrom >= FullFor && now - _recoverSince >= ReviveLeast;
            if (now - _recoverSince < RecoverMost)
            {
                // Not attacking till the HP is full (the user: "canı dolmadan saldırmasın"); hit meanwhile: the potions go on.
                // The walking keys are let go below only where it stands (held on while walking away or on the way).
                if (_attackHeld)
                {
                    actions.Add(new KeyUpAction(p.Keys.Attack));
                    _attackHeld = false;
                }
                if (full)
                    SetMoves([], actions);
                Enter(BotPhase.Recovering, now);
                if (hit && !_toldHit)
                {
                    _toldHit = true;
                    actions.Add(new NoteAction("💀 Can dolarken vuruluyor; saldırılmıyor, iksir içilmeye devam ediliyor."));
                }
                if (!full)
                {
                    // Not standing still meanwhile (the user, 2026-12-09: "boş boş dümdüz beklemesin kaçmış olsun
                    // tehlikeden"): on the way to the seller or the area the walk goes on, at the farm it walks away
                    // from the mobs; the C and I windows not looked at any more (nothing changes there by dying).
                    if (_trip != null)
                    {
                        if (!Trip(view, now, p, actions, hit))
                            Release(actions, p);
                        Enter(BotPhase.Recovering, now);
                    }
                    else
                        Flee(view, now, p, actions);
                    return actions;
                }
                if (_fleeing)
                {
                    _fleeing = false;
                    SetMoves([], actions);
                }
            }
            else
            {
                if (hp < FullHp || _windowLow)
                    actions.Add(new NoteAction($"💀 Can {RecoverMost.TotalSeconds:0} saniyede dolmadı (%{hp * 100:0}); farma yine de devam ediliyor."));
                _windowLow = false;
            }
            if (_revived == Revived.Filling)
                Rebuff(view, now, hp, p, actions);
        }
        if (_revived == Revived.Buffing && !hit)
        {
            Enter(BotPhase.Buffing, now);
            Release(actions, p);
            if (_buffs.Count > 0)
            {
                if (now >= _buffAt)
                {
                    int slot = _buffs.Dequeue();
                    actions.Add(new KeyTapAction(p.Keys.Skills[slot]));
                    if (slot < _pressedAt.Length)
                        _pressedAt[slot] = now;
                    if (slot < _skillAt.Length)
                        _skillAt[slot] = now + TimeSpan.FromSeconds(p.SkillEverySec[slot]);
                    _buffAt = now + BuffGap;
                }
                return actions;
            }
            if (now < _buffAt)
                return actions;
            _revived = Revived.No;
            Enter(BotPhase.Searching, now);
        }
        // At the start the windows are looked at first, the buffs pressed after (the user's order).
        // Walking to an item: no skill pressed meanwhile (a buff's cast stops the walk; the user: "eşyaya giderken
        // … karıştırmaması lazım işleri"); pressed once it is taken or left.
        if (_revived == Revived.No && _start is not (StartStep.Look or StartStep.Map) && (_lastItem == null || hit) && now >= _clickQuiet)
        {
            if (ScreenSkillsOn(view, p))
                AutoSkills(view, now, p, actions);
            else
                Skills(now, p, actions);
        }

        // Just started: C, then I, closed, the buffs: then the farm.
        if (_start != StartStep.Done && StartSteps(view, now, p, actions, hit))
            return actions;
        // The important items on the screen kept in mind by their place (gone back to when out of sight).
        KeepWanted(view, now, actions);
        // On the way: an important item on the screen (an event item dropped by a mob fought there) taken first.
        if (_trip != null && TripLoot(view, now, p, actions, hit, hp))
            return actions;
        // On the way to the seller (or back): walked on.
        if (Trip(view, now, p, actions, hit))
            return actions;
        // In a calm moment the character and inventory windows opened and looked at.
        if (Look(view, now, p, actions, hit))
            return actions;
        // Once a minute the character window a moment, for the EXP (fighting goes on).
        ExpPeek(view, now, p, actions, hp);
        // Caught in trees (stuck, or the screen covered with leaves): out of there, the spot kept off.
        if (Caught(view, now, p, actions))
            return actions;
        // Out of the farm area: walked back (fighting back only what hits).
        if (Leash(view, now, p, actions, hit))
            return actions;
        // A short break now and then (the setting "Kısa mola").
        if (BreakTick(view, now, p, actions, hit))
            return actions;

        // A target given up stays selected (its bar shows) until another mob is hit: not followed again.
        if (_abandoned is double left && (!state.HasTarget || now - _abandonedAt > TimeSpan.FromSeconds(20)
                                          || Math.Abs((state.TargetHp ?? 0) - left) > 0.03))
            _abandoned = null;
        bool bar = state.HasTarget && _abandoned == null;
        // Gathering a group: the bar is of the mob touched last (not followed, not a kill when it goes).
        bool pulling = _pull == PullState.Pulling || GatherThoughHit(view, now, p, hp, hit, bar, actions);
        // Walking to an item: finished first (it turned to the mobs and back each half second, zigzagging, never
        // reaching it: the user "yere eşya düşünce çok değişik davranıyor"), unless the HP falls under the potion limit.
        // An item to be taken on the ground: gone for even in a fight (the user: "savaşıyor isek bile o eşyanın yanına
        // gidip alacağız"; before only the important ones were), the HP above the potion limit; the fight goes on after.
        // The important ones wherever on the screen, the others near.
        bool fighting = bar || hit || pulling;
        // An important item's name gone off the screen (a fight, the area's limit, the bag emptied): gone back for it.
        if (_lastItem == null && SeekWanted(view, now, p, actions, hit, hp))
            return actions;
        if (p.PickUpDrops && hp >= p.PotionHpBelow && (_lastItem != null || fighting && Takeable(view).Count > 0)
            && Loot(view, now, p, actions, fight: fighting))
            return actions;
        if (bar)
        {
            _metinBarGoneAt = null;
            if (!pulling && Target(view, now, p, actions))
                return actions;
        }
        else if (_barSeen)
        {
            if (pulling)
                _barSeen = false;
            else if (!MetinBarLost(now, actions))
                Killed(now, p, actions); // the target's bar gone
        }
        else if (!pulling && GoalGone(view, now))
            Killed(now, p, actions); // hit with no bar, its name gone
        // Items only once the mobs are done: none targeted, none hitting (the pickup key after a kill still pressed).
        bool afterKill = Phase == BotPhase.Looting && _lastItem == null && _pickupTaps < 3;
        if (!bar && (!hit || afterKill) && !pulling && p.PickUpDrops && Loot(view, now, p, actions))
            return actions;
        GrabPassing(view, now, p, actions);
        pulling = Pull(view, now, p, hp, hit, actions);
        // A trip or the bag due: no more mobs gone to, only what hits fought; standing still the engine starts it
        // (with mobs gathered all the time it never was calm: the potions ran out, no trip).
        if (HoldPull && !bar && !hit && !pulling)
        {
            _goal = null;
            // The bag due: out of the farm area first (what is thrown there isn't picked up again).
            if (GoOutside && WalkOut(view, now, p, actions))
                return actions;
            Release(actions, p);
            Enter(BotPhase.Searching, now);
            Waiting = _lastItem == null;
            return actions;
        }
        // To the nearest mob, hit next to it (also with a target's bar showing: the attack key only next to a mob).
        if (Approach(view, now, p, actions, bar, pulling, hit))
            return actions;
        _goal = null;
        // A bar and no mob to go to, its HP not going down a moment: given up at once (it stood still 10 s waiting:
        // the user "bazen hiç bir şey yapmadan bekliyor").
        if (bar && !hit && now - _targetLowAt >= BarNoMobMost)
        {
            _abandoned = view.State.TargetHp ?? 0;
            _abandonedAt = now;
            _barSeen = false;
            bar = false;
        }
        // Nothing at all: to where mobs were many, or round the farm area (without the little map: looked round).
        if (!bar && MapRoam(view, now, p, actions))
            return actions;
        Release(actions, p);
        if (!bar)
            Roam(view, now, p, actions);
        return actions;
    }

    /// <summary>
    /// The bar says full: the character window opened, its HP read (the engine sends it), compared with the most HP
    /// over the bar. Lower: potions on, asked again a moment later. True while waiting for it.
    /// </summary>
    private bool CheckHp(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions, bool hit)
    {
        if (_hpMost is not int most || most <= 0)
            return false; // nothing to compare with: the bar believed
        switch (_hpCheck)
        {
            case HpCheck.None:
                if (hit || LookBusy)
                    return LookBusy;
                Volatile.Write(ref _windowHp, -1);
                _lookSteps.Enqueue(((_, _, _) => { _lookOpen = p.Keys.Character; return [new KeyTapAction(p.Keys.Character)]; }, WindowShows));
                _lookSteps.Enqueue(((_, _, _) => { _lookOpen = null; return [new ShotAction("karakter-penceresi"), new KeyTapAction(p.Keys.Character)]; }, WindowGoes));
                _lookWait = now;
                _hpCheck = HpCheck.Asked;
                _hpCheckAt = now;
                Look(view, now, p, actions, hit, force: true);
                return true;
            case HpCheck.Asked:
                int seen = Volatile.Read(ref _windowHp);
                if (seen < 0)
                {
                    if (now - _hpCheckAt < TimeSpan.FromSeconds(6))
                        return true;
                    _hpCheck = HpCheck.Done; // not read: the bar believed
                    _windowLow = false;
                    actions.Add(new NoteAction("💀 C penceresindeki can okunamadı; can barına güveniliyor."));
                    return false;
                }
                _hpCheck = HpCheck.Done;
                _hpCheckAt = now;
                if (seen < most * FullHp && ++_windowLowTimes > WindowLowMost)
                {
                    _windowLow = false;
                    actions.Add(new NoteAction($"💀 C penceresinde can {WindowLowMost + 1} kez üst üste {seen:N0}/{most:N0} okundu ama can barı dolu; can barına güveniliyor."));
                    return false;
                }
                if (seen < most * FullHp)
                {
                    if (!_windowLow)
                        actions.Add(new NoteAction($"💀 Can barı dolu görünüyor ama C penceresinde can {seen:N0}/{most:N0}; iksir içilmeye devam ediliyor."));
                    _windowLow = true;
                    return true;
                }
                _windowLow = false;
                actions.Add(new NoteAction($"💀 Can C penceresinde de dolu ({seen:N0}/{most:N0})."));
                return false;
            default:
                return _windowLow;
        }
    }

    /// <summary>Back up with the HP full: the buffs (gone with the death) all pressed again before farming on.</summary>
    private void Rebuff(VisionView view, TimeSpan now, double hp, BotProfile p, List<BotAction> actions)
    {
        _buffs.Clear();
        var keys = p.Keys.Skills;
        for (int i = 0; i < keys.Length; i++)
            if (ScreenSkillsOn(view, p)
                    ? i < view.Skills!.Count && view.Skills[i].Filled && _kinds[i] == SkillKind.Buff
                    : i < p.SkillEverySec.Length && p.SkillEverySec[i] > 0)
                _buffs.Enqueue(i);
        _buffAt = now;
        _revived = Revived.Buffing;
        actions.Add(new NoteAction(_buffs.Count > 0
            ? $"💀 Can %{hp * 100:0}; önce buff skilleri basılıyor ({_buffs.Count} skill), sonra farma devam."
            : $"💀 Can %{hp * 100:0}; farma devam ediliyor."));
    }

    /// <summary>
    /// The potions whatever the engine does meanwhile (the bag looked at, resting after a throw, the M map, the potion
    /// key's slot filled, a window closed: the brain doesn't tick then; the user, 2026-12-14: "her ne olursa olsun buff
    /// ve canı basmamız lazım"; 17:06 hit through two looks at the bag, died 40 s on). The brain's own timers: no
    /// potion twice.
    /// </summary>
    internal List<BotAction> PotionGuard(TimeSpan now, double? hp, double? mp)
    {
        var actions = new List<BotAction>();
        if (_dead || hp is not double h || h <= 0.005)
            return actions;
        Potions(new GameState(now, 0, 0, h, mp, 0, 0), h, profile(), actions);
        return actions;
    }

    /// <summary>The potions by the set limits; <paramref name="filling"/>: back up, HP potions until it's full.</summary>
    private void Potions(GameState state, double hp, BotProfile p, List<BotAction> actions, bool filling = false)
    {
        var gap = TimeSpan.FromMilliseconds(Math.Max(500, p.PotionCooldownMs));
        if ((hp < p.PotionHpBelow || filling) && state.Time - _hpPotionAt >= gap)
        {
            // Pressed twice (the user: "2 kere bassın pota bazen görmüyor ama 1 kullanıldı diye saysın"); a wrong count
            // is put right at the next look at the inventory.
            actions.Add(new KeyTapAction(p.Keys.HpPotion));
            actions.Add(new KeyTapAction(p.Keys.HpPotion) { Again = true });
            _hpPotionAt = state.Time;
        }
        if (state.Mp is double mp && mp < p.PotionMpBelow && state.Time - _mpPotionAt >= gap)
        {
            actions.Add(new KeyTapAction(p.Keys.MpPotion));
            _mpPotionAt = state.Time;
        }
    }

    /// <summary>The skills by the timers set for them (0 s: not used); one a tick.</summary>
    private void Skills(TimeSpan now, BotProfile p, List<BotAction> actions)
    {
        var keys = p.Keys.Skills;
        if (_skillAt.Length != keys.Length)
        {
            _skillAt = new TimeSpan[keys.Length];
            Array.Fill(_skillAt, now);
        }
        for (int i = 0; i < keys.Length; i++)
        {
            int every = i < p.SkillEverySec.Length ? p.SkillEverySec[i] : 0;
            if (every <= 0 || now < _skillAt[i])
                continue;
            actions.Add(new KeyTapAction(keys[i]));
            _skillAt[i] = now + TimeSpan.FromSeconds(every);
            return;
        }
    }

    /// <summary>
    /// A target's bar shows: whether its HP goes down. Not for <see cref="GiveUpTarget"/>: given up (true: done this
    /// tick). The walking to it and hitting it are <see cref="Approach"/>'s (the attack key only next to a mob).
    /// </summary>
    /// <summary>A bar with no mob to go to is given up this soon.</summary>
    internal static readonly TimeSpan BarNoMobMost = TimeSpan.FromSeconds(2.5);

    private bool Target(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions)
    {
        double target = view.State.TargetHp ?? 0;
        if (!_barSeen)
        {
            _barSeen = true;
            _targetLow = target;
            _targetLowAt = now;
        }
        _goalHadBar = true;
        // In a group the bar goes to the next mob when one dies (the attack key held picks the next): counted.
        if (_targetLow < 0.15 && target > _targetLow + 0.3)
        {
            // The stone broken, the bar on a mob next to it now (seen 2026-12-10 20:54: no "broken" told).
            if (_goalMetin && _goal != null)
            {
                actions.Add(new NoteAction("🪨 Metin taşı kırıldı."));
                _goalMetin = false;
                _goal = null;
            }
            Kills++;
            _targetLow = target;
            _targetLowAt = now;
            return false;
        }
        if (target < _targetLow - 0.005)
        {
            _targetLow = target;
            _targetLowAt = now;
            return false;
        }
        var giveUp = _goalMetin && _goal != null ? MetinGiveUp : GiveUpTarget;
        if (now - _targetLowAt < giveUp)
            return false;
        Release(actions, p);
        actions.Add(new NoteAction(giveUp == MetinGiveUp
            ? $"🪨 Metin taşının canı {giveUp.TotalSeconds:0} sn'dir düşmüyor; bir süre bırakıldı."
            : $"👁 Hedefin canı {giveUp.TotalSeconds:0} sn'dir düşmüyor; başka moba geçiliyor."));
        // The mob nearest the middle (the one hit, most likely) isn't gone for again for a while.
        Abandon(view, now);
        return true;
    }

    /// <summary>
    /// After a kill: the pickup key a few times; then the items near by their names, walked to with the direction
    /// keys and taken with the pickup key next to them (no mouse).
    /// </summary>
    /// <summary>The items to go to and take: not to be left lying, their name read, not given up a while, not behind an
    /// obstacle; the important ones wherever on the screen, the others near the character. The important first.</summary>
    private List<ScreenItem> Takeable(VisionView view)
    {
        int h = view.State.Height;
        var me = Stands(view.State);
        return view.Items
            .Where(i => !i.Skip && !i.Reading && (i.Important || Distance(Lies(i, h), me) <= h * (IsYang(i) ? YangReach : ItemReach))
                        && (!OnMetin || i.Event)
                        && !_leftItems.Any(l => Distance(l.Spot, i.Spot) <= h * 0.04) && Fits(i) && !TowardsBad(Lies(i, h), view))
            .OrderByDescending(i => i.Important).ThenBy(IsYang)
            .ToList();
    }

    private static bool IsYang(ScreenItem i) => i.Name == "Yang";

    /// <summary>Walking (to a mob, gathering) over a yang: the pickup key pressed in passing, the walk going on (the user
    /// 2026-12-12: "yangların üzerlerinden geçiyor ama almıyor"). Not with anything to be left lying near the feet.</summary>
    private void GrabPassing(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions)
    {
        if (!p.PickUpDrops || OnMetin || now < _nextPickup)
            return;
        int h = view.State.Height;
        var me = Stands(view.State);
        // Not one left (its junk by it: the junk's name hidden a moment, the junk taken; 2026-12-13 03:39).
        if (!view.Items.Any(i => IsYang(i) && !i.Skip && Distance(Lies(i, h), me) <= h * PressNear
                                 && !_leftItems.Any(l => Distance(l.Spot, i.Spot) <= h * 0.04))
            || view.Items.Any(i => (i.Skip || i.Reading) && Distance(Lies(i, h), me) <= h * JunkBy))
            return;
        actions.Add(new KeyTapAction(p.Keys.Pickup));
        NotePickup(view, "yürürken dibindeki yang için Z'ye basıldı");
        _nextPickup = now + TimeSpan.FromMilliseconds(400);
    }

    private bool Loot(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions, bool fight = false)
    {
        int h = view.State.Height;
        if (fight && _lastItem == null)
            _pickupTaps = 3; // no pickup taps in a fight: straight to the item
        // Breaking a Metin stone: only the event items taken meanwhile (the user, 2026-12-10: "metin keserken … sadece
        // etkinlik itemleri toplansın"); the rest once it is broken.
        if (OnMetin)
        {
            _pickupTaps = 3;
            if (_lastItem is Point going && !view.Items.Any(i => i.Event && Distance(i.Spot, going) <= h * 0.08))
                _lastItem = null;
            if (_lastItem == null && Takeable(view).Count == 0)
                return false;
        }
        // No item's name near: no pickup taps (it stood still pressing the key after every kill: the user "boş
        // dururken çok sık eşya topluyor yazıyor").
        // Nor when one near is to be left lying (or its name still being read): the key would take it too (the user:
        // "atacağı itemleri hiç almasın").
        var around = view.Items.Where(i => Distance(Lies(i, h), Stands(view.State)) <= h * ItemReach).ToList();
        if (Phase == BotPhase.Looting && _lastItem == null && _pickupTaps < 3 && (around.Count == 0 || around.Any(i => i.Skip || i.Reading)))
            _pickupTaps = 3;
        if (Phase == BotPhase.Looting && _lastItem == null && _pickupTaps < 3)
        {
            SetMoves([], actions);
            if (now >= _nextPickup)
            {
                actions.Add(new KeyTapAction(p.Keys.Pickup));
                NotePickup(view, "kesimden sonra Z'ye basıldı");
                _pickupTaps++;
                _nextPickup = now + TimeSpan.FromMilliseconds(450);
            }
            return true;
        }
        // The bag full: items aren't walked to (they can't be taken; the user: "envanter doldu ama bot eşyalara gidip
        // duruyor"). Only the pickup key after a kill (yang goes to the purse, not the bag).
        if (view.BagFull)
        {
            if (view.Items.FirstOrDefault(i => i.Important) is { Name: { } full } && now - _bagFullImportantToldAt >= TimeSpan.FromMinutes(1))
            {
                _bagFullImportantToldAt = now;
                actions.Add(new NoteAction($"⭐ Yerde önemli eşya var ({full}) ama çanta dolu; alınamıyor. Çantada yer açılınca alınacak."));
            }
            _lastItem = null;
            return false;
        }
        var me = Stands(view.State);
        // The important ones wherever on the screen, the others only near; the important first.
        var near = Takeable(view);
        // Mobs all round in a fight: no walking through them (it couldn't, stood pushing at them); only what the pickup
        // key takes from here (and the important ones), the rest once the fight is over.
        bool crowd = fight && Surrounded(view);
        if (crowd)
        {
            int all = near.Count;
            near = near.Where(i => i.Important || Distance(Lies(i, h), me) <= h * PressNear).ToList();
            if (near.Count < all && !_crowdTold)
            {
                _crowdTold = true;
                actions.Add(new NoteAction("👁 Moblar etrafı sarmış: uzaktaki eşya dövüş bitince alınacak."));
            }
        }
        if (!crowd)
            _crowdTold = false;
        // The same item followed while walking to it (it moves on screen as the character walks).
        ScreenItem? item = null;
        if (_lastItem is Point last)
        {
            // Followed while its name is read again too (it moves on screen as the character walks: read anew; it was
            // dropped then and another one taken, then back: the user "3 eşyanın arasında bi oraya bi buraya gidip duruyor").
            item = view.Items
                // One whose name isn't read yet only right where it was (its own name read anew; 2026-12-11 02:22/02:24:
                // the yang gone, an unread junk by it followed on as the same one and pressed for).
                .Where(i => !i.Skip && (!i.Reading || Distance(i.Spot, last) <= h * 0.02) && !_leftItems.Any(l => Distance(l.Spot, i.Spot) <= h * 0.04) && Fits(i)
                            && Distance(i.Spot, last) <= h * 0.08)
                .OrderBy(i => Distance(i.Spot, last)).Cast<ScreenItem?>().FirstOrDefault();
            // Gone right after the pickup key: taken (how far it was told, to learn the pickup's reach).
            if (item == null && now - _pickedAt <= (p.VisionPickByClick ? TimeSpan.FromSeconds(3) : TimeSpan.FromSeconds(1.5)))
            {
                actions.Add(new NoteAction(p.VisionPickByClick ? "👁 Eşya tıklanarak alındı."
                    : $"👁 Eşya Z ile alındı{(_lastItemName is { } took ? $" ({took})" : "")} (karaktere uzaklığı: yatay {_pickedOff.X} px, dikey {_pickedOff.Y} px)."));
                if (_lastItemImportant)
                    WantedTaken(_lastItemName, view);
                _itemSwitches.Clear();
            }
            // Lost from sight without being taken: another one is gone to. Often within a short while: going to and fro
            // between the items; the ones near left for a while (no endless walking about).
            // Lost right by the character: its name under the character's own or a mob's (seen 2026-12-09: the item at
            // the character's feet left as "to and fro" 26 times a night, taken a few seconds later). Waited for there a
            // little longer (the keys held as they were), not counted as a switch to another.
            else if (item == null && Distance(last, me) <= h * HiddenNear && now - _itemSeenAt < HiddenWait)
            {
                // Within the pickup key's reach: the keys let go and the key pressed from here, not walked on past it
                // (2026-12-11 21:45: a lone yang at the feet, its name under the mobs' names, walked over 2-3 times and
                // left as "gidip geliyordu"). Not with anything to be left lying by it, nor after a click on it.
                if (!p.VisionPickByClick && _clickStop == null && Distance(_lastLies, me) <= h * PressNear
                    // Nothing to be left by the item nor by the character (the key takes what lies nearest the character:
                    // 2026-12-11 23:56 a pelt 37 px off the feet on the item's other side taken). An important one: pressed
                    // for all the same (the user 2026-12-15: a junk taken is thrown later, the event item is not missed).
                    && (_lastItemImportant || !view.Items.Any(i => (i.Skip || i.Reading)
                        && (Distance(Lies(i, h), _lastLies) <= h * JunkBy || Distance(Lies(i, h), me) <= h * JunkBy))))
                {
                    SetMoves([], actions);
                    if (now >= _nextPickup)
                    {
                        actions.Add(new KeyTapAction(p.Keys.Pickup));
                        NotePickup(view, "adı bir an örtülen eşyaya, dibindeyken Z'ye basıldı");
                        _pickedAt = now;
                        _pickedOff = new Point(_lastLies.X - me.X, _lastLies.Y - me.Y);
                        _nextPickup = now + TimeSpan.FromMilliseconds(400);
                    }
                }
                return true;
            }
            // Its name gone a moment (a mob or a number over it): waited for where the character is, not off to the mobs.
            else if (item == null && near.Count == 0 && now - _itemSeenAt < ItemLostWait)
            {
                SetMoves([], actions);
                return true;
            }
            else if (item == null && (_itemSwitches.Count == 0 || now - _itemSwitches[^1] >= TimeSpan.FromSeconds(1)))
            {
                // (Counted at most once a second: a label flickering in one place is not a walk to and fro.)
                _itemSwitches.Add(now);
                _itemSwitches.RemoveAll(t => now - t > SwitchWindow);
                if (_itemSwitches.Count >= SwitchesMost)
                {
                    _itemSwitches.Clear();
                    // The yangs left (the items to sell kept: a big axe missed for a yang, 2026-12-12); only with no
                    // yang about the other items.
                    var leave = near.Any(IsYang) ? near.Where(IsYang) : near.Where(i => !i.Important);
                    foreach (var i in leave)
                        _leftItems.Add((i.Spot, now + TimeSpan.FromSeconds(45)));
                    _lastItem = null;
                    _stillSince = null;
                    SetMoves([], actions);
                    actions.Add(new NoteAction("👁 Eşyalar arasında gidip geliyordu (hiçbiri alınamadı); yakındakiler bir süre bırakıldı."));
                    return false;
                }
            }
        }
        // An important one seen while walking to another: that one first. Walking to a yang: any other item first.
        if (item is { Important: false } && near.FirstOrDefault(i => i.Important) is { Important: true } first)
            item = null;
        else if (item is { } y && IsYang(y) && near.Any(i => !IsYang(i)))
            item = null;
        if (item == null)
        {
            item = near.OrderByDescending(i => i.Important).ThenBy(IsYang).ThenBy(i => Distance(Lies(i, h), me)).Cast<ScreenItem?>().FirstOrDefault();
            if (item == null)
            {
                _lastItem = null;
                return false;
            }
            _itemSince = now;
            _itemTries = 0;
            _itemNearSince = null;
            _pass = null;
            _stillSince = null;
            _clickStop = null;
            if (item.Value is { Important: true, Name: { } name })
                actions.Add(new NoteAction($"⭐ Yerde önemli eşya: {name} → alınıyor" + (fight ? " (dövüş bir an bırakıldı)." : ".")));
            else if (fight)
                actions.Add(new NoteAction($"👁 Dövüş sırasında yerde alınacak eşya: {item.Value.Name ?? "adı okunamayan"} → alınıyor, sonra dövüşe dönülecek."));
        }
        var it = item.Value;
        // Followed on while its name is read anew: no key for it till read (2026-12-11 04:50/04:51: the yang taken, the
        // junk under it seen at the same place, followed as the yang and pressed for). Stood still, waited for.
        if (it.Reading && it.Name == null)
        {
            if (now - (_unreadSince ??= now) >= UnreadWaitMost)
            {
                _unreadSince = null;
                LeaveItem(it, now, actions, "👁 Takip edilen eşyanın adı okunamadı; bırakıldı.");
                return true;
            }
            _lastItem = it.Spot;
            _itemSeenAt = now;
            SetMoves([], actions);
            return true;
        }
        _unreadSince = null;
        if (crowd && !it.Important && Distance(Lies(it, h), me) > h * PressNear)
        {
            _lastItem = null;
            _stillSince = null;
            SetMoves([], actions);
            return false;
        }
        _itemSeenAt = now;
        // The keys held back (the game not in front): nothing reached the game, so no time or press counts against the
        // item (it was left as "someone else's" though the pickup key never got there).
        if (view.KeysHeldBack)
            (_itemSince, _itemNearSince, _itemTries, _stillSince, _clickStop) = (now, null, 0, null, null);
        // The important ones: more time and more tries before giving up (the user: "kaçırırsa").
        bool yang = it.Name == "Yang";
        var walkMost = it.Important ? ImportantWalkMost : yang ? YangWalkMost : ItemWalkMost;
        var nearMost = it.Important ? ImportantNearMost : yang ? YangNearMost : ItemNearMost;
        int triesMost = it.Owned ? (it.Important ? 3 : 2) : it.Important ? 8 : 4;
        // The chat said the item tried is someone else's: left at once.
        if (_notMine && _itemTries > 0)
        {
            _notMine = false;
            LeaveItem(it, now, actions, "👁 Başkasının eşyası (sohbette sarı uyarı çıktı); bırakıldı.");
            return true;
        }
        _notMine = false;
        // The chat said it doesn't fit (a two-slot one, single slots free): left, the same name too, till room is made.
        if (_noRoom && _itemTries > 0)
        {
            _noRoom = false;
            if (it.Name is { } n)
                lock (_noRoomNames) _noRoomNames[n] = now + NoRoomFor;
            LeaveItem(it, now, actions, "🎒 Eşya çantaya sığmıyor (sohbette \"yeterli boşluk yok\"); bırakıldı, çantada yer açılınca yeniden alınacak.");
            // Its name not read: that spot left as long.
            if (it.Name == null)
                _leftItems.Add((it.Spot, now + NoRoomFor));
            return true;
        }
        _noRoom = false;
        _lastItem = it.Spot;
        (_lastItemName, _lastItemImportant) = (it.Name, it.Important);
        _lastLies = Lies(it, h);
        Enter(BotPhase.Looting, now);
        var at = Lies(it, h);
        // One to be left lying (or still being read) by it: the pickup key takes the nearest, so the wanted one is gone to
        // from its own side, away from the junk (the user: "yang üstte ise yukarı taraftan z ye basar, alt eşya ise alt
        // taraftan basar"); before it was left lying then, and the farm ground filled with what could never be taken.
        var junkBy = it.Important ? [] : view.Items
            .Where(i => (i.Skip || i.Reading) && i.Spot != it.Spot && Distance(Lies(i, h), at) <= h * JunkBy)
            .OrderBy(i => Distance(Lies(i, h), at)).ToList();
        Point? junkAt = junkBy.Count > 0 ? Lies(junkBy[0], h) : null;
        // Yang with one to be thrown by it: left (the user 2026-12-11: "çöp olan yangı bırakalım"; the yang on the ground
        // little against the items sold, the junk taken with it filled the bag).
        if (yang && junkBy.Any(i => i.Skip))
        {
            string junkName = junkBy.First(i => i.Skip).Name is { Length: > 0 } n ? $" ({n})" : "";
            LeaveItem(it, now, actions, $"👁 Yang'ın dibinde atılacak eşya var{junkName}; yang bırakıldı.");
            return true;
        }
        // Only names still being read by it (seen 2026-12-10 23:3x: two yangs side by side, the other's name not read yet,
        // one clicked; the user: "alınacak itemler yan yana iken mouse ile tıklamaya gerek yok"): a moment waited for them
        // to be read before a click; read as wanted ones, Z takes them all.
        bool onlyReading = junkBy.Count > 0 && junkBy.All(i => i.Reading && !i.Skip);
        if (!onlyReading)
            _readHoldSince = null;
        if (junkAt is Point junk)
        {
            double jx = at.X - junk.X, jy = at.Y - junk.Y, jd = Math.Sqrt(jx * jx + jy * jy);
            if (jd < 1)
                (jx, jy, jd) = (0, -1, 1); // right on top of each other: from above
            at = new Point((int)Math.Round(at.X + jx / jd * h * SideStep), (int)Math.Round(at.Y + jy / jd * h * SideStep));
        }
        double dx = at.X - me.X, dy = at.Y - me.Y, d = Math.Sqrt(dx * dx + dy * dy);
        if (_attackHeld)
        {
            actions.Add(new KeyUpAction(p.Keys.Attack));
            _attackHeld = false;
        }
        // Clicked on its name (the user: "mouse ile de tıklayabilir alınması gereken eşyalara"): the game walks there and
        // takes that very one (not the junk nearest the character); clicked again a moment later while it lies there.
        if (p.VisionPickByClick)
        {
            SetMoves([], actions);
            int clicksMost = it.Owned ? 2 : it.Important ? 8 : 5;
            if (now - _itemSince >= walkMost || _itemTries >= clicksMost && now >= _nextPickup)
            {
                LeaveItem(it, now, actions, it.Owned
                    ? "👁 Sahipli eşya alınamadı (başkasının); sahiplik kalkınca tekrar denenecek."
                    : "👁 Eşya tıklandığı hâlde alınamadı; bir süre bırakıldı.");
                return true;
            }
            if (now >= _nextPickup)
            {
                actions.Add(new ClickAction(it.Spot));
                NotePickup(view, $"{(it.Name ?? "adı okunamayan")} eşyanın adına tıklandı{(it.Owned ? " (sahipli)" : "")}");
                _itemTries++;
                _pickedAt = now;
                _pickedOff = new Point((int)dx, (int)dy);
                // Walking there takes a while when it is far.
                _nextPickup = now + TimeSpan.FromMilliseconds(Math.Clamp(600 + d * 4, 900, 2500));
            }
            return true;
        }
        // Junk right by it: the character stopped, then the wanted one's name clicked (the game walks there and takes
        // that very one, not the junk nearest). A point of the name no other name covers; none: gone to from its side.
        bool pile = junkAt == null && !it.Important && Piled(it, view.Items, h);
        Point? free = (junkAt != null || pile) && Distance(Lies(it, h), me) <= h * ClickNear ? FreePoint(it, view) : null;
        // Clicked once: the game walks the character there; no arrow key for this item any more (the user: "mouse ile
        // basarken … karakter hareket ettiriliyor ya da başka bir tuşa basılıyor"). Seen: a mob coming by its name, no
        // free point of it left, and the arrow keys walked the character off the game's own walk.
        bool clicked = _clickStop != null && _itemTries > 0;
        if (free != null || clicked)
        {
            SetMoves([], actions);
            _clickQuiet = Max(_clickQuiet, _nextPickup);
            // The name sliding on screen (the game still walking the character from the click before): not clicked till
            // it stands (the mouse takes ~0.4 s to get there; the name gone on meanwhile, the click fell where it was,
            // maybe on the junk by it).
            if (_clickSpotWas is not Point spotWas || Distance(spotWas, it.Spot) > 2)
                _labelMovedAt = now;
            _clickSpotWas = it.Spot;
            int clicksMost = yang ? 1 : it.Owned ? 2 : it.Important ? 5 : 3;
            if (now - _itemSince >= walkMost || _itemTries >= clicksMost && now >= _nextPickup)
            {
                _clickStop = null;
                LeaveItem(it, now, actions, it.Owned
                    ? "👁 Sahipli eşya alınamadı (başkasının); sahiplik kalkınca tekrar denenecek."
                    : "👁 Dip dibe eşyalar arasındaki eşya tıklandığı hâlde alınamadı; bir süre bırakıldı.");
                return true;
            }
            // Its name covered a while after the click (a mob by it): left a while, not walked to with the keys.
            if (free == null && now >= _nextPickup + ClickCoveredMost)
            {
                _clickStop = null;
                LeaveItem(it, now, actions, "👁 Tıklanan eşyanın adı örtülü kaldı (yanında mob); bir süre bırakıldı.");
                return true;
            }
            if (_clickStop == null)
            {
                _clickStop = now;
                if (_nextPickup < now + StopBeforeClick)
                    _nextPickup = now + StopBeforeClick;
                _clickQuiet = Max(_clickQuiet, _nextPickup);
                return true;
            }
            if (free != null && onlyReading && _itemTries == 0 && now - (_readHoldSince ??= now) < ReadHoldMost)
                return true;
            // Yang never clicked for junk by it (the user 2026-12-12: "arada kalan yangları almaya uğraşmasın, alamıyorsa
            // boşa uğraşmasın"); in a pile of names once (the user said yes to it the same day), not taken: left.
            if (yang && !pile)
            {
                LeaveItem(it, now, actions, "👁 Yang'ın dibinde adı okunamayan eşya var; yanga tıklanmadı, bırakıldı (uğraşılmıyor).");
                return true;
            }
            if (free is Point click && now >= _nextPickup && now - _clickStop.Value >= StopBeforeClick && now - _labelMovedAt >= LabelStillFor)
            {
                actions.Add(new ClickAction(click));
                actions.Add(new HoverAction(Aside(view.State)));
                NotePickup(view, $"{(it.Name ?? "adı okunamayan")} eşyanın adına tıklandı (dip dibe eşyalar; önce durdu){(it.Owned ? " (sahipli)" : "")}");
                _itemTries++;
                _pickedAt = now;
                _pickedOff = new Point((int)dx, (int)dy);
                _nextPickup = now + TimeSpan.FromMilliseconds(Math.Clamp(600 + d * 4, 1500, 2500));
                _clickQuiet = _nextPickup;
            }
            return true;
        }
        _clickStop = null;
        // Near it a short while and not taken: left (no long fine-tuning; the user: "milimetrelik ayar yapmaya
        // çalışıyor, çok oyalanıyor").
        if (d <= h * StepReach)
            _itemNearSince ??= now;
        if (_itemNearSince is { } nearSince && now - nearSince >= nearMost || now - _itemSince >= walkMost)
        {
            LeaveItem(it, now, actions, it.Owned
                ? "👁 Sahipli eşya alınamadı (başkasının); sahiplik kalkınca tekrar denenecek."
                : "👁 Eşya kısa sürede alınamadı; bırakıldı, devam ediliyor.");
            return true;
        }
        // Close enough for the pickup key (seen: it takes from ~25 px; at first tried from further, then closer). One to be
        // left lying by it: right on the spot on the wanted one's side.
        double reach = junkAt != null ? PickReachClose : _itemTries < 2 ? PickReach : PickReachClose;
        if (d > h * reach)
        {
            // Within the key's reach on the way and the nearest of what lies around (nothing to be left as near): the key
            // pressed while walking on (it went to and fro by its spot, never right on it, and never pressed).
            var lies = Lies(it, h);
            double dItem = Distance(lies, me);
            bool pressed = false;
            // Walking on: pressed only from nearer (in a crowd, where it stands, from as far as the key takes).
            // An important one: no junk keeps the key back (the user 2026-12-15: an event item with junk dropped by it was
            // waited at so long the user took it; a junk taken is thrown later, the event item is worth far more).
            var blocker = it.Important ? null : view.Items.Where(i => (i.Skip || i.Reading) && i.Spot != it.Spot && Distance(Lies(i, h), me) <= dItem + h * EarlyJunkMargin)
                .Cast<ScreenItem?>().FirstOrDefault();
            PassedBy(it, dItem, h, blocker, now < _nextPickup, actions);
            // Right by it a moment after the last press: pressed again (it walked on past it in the wait: 62 times a day
            // "Z'ye az önce basılmıştı"); an important one also from the key's whole reach once it gets no nearer (43
            // times "Z için 30 px'e kadar yaklaşılması bekleniyordu", walked past it).
            bool ready = now >= _nextPickup || dItem <= h * (it.Important ? PressNear : EarlyPress) && now - _pickedAt >= PressAgain;
            bool passing = it.Important && dItem <= h * PressNear && _lastDItem is double was && dItem >= was;
            _lastDItem = dItem;
            // An important one: from the key's whole reach at once, again and again while walking on to it.
            if ((dItem <= h * (crowd || it.Important ? PressNear : EarlyPress) || passing) && ready && blocker == null)
            {
                pressed = true;
                _pass = null;
                actions.Add(new KeyTapAction(p.Keys.Pickup));
                NotePickup(view, $"{(it.Name ?? "adı okunamayan")} eşyaya yaklaşırken Z'ye basıldı ({dItem:0} px){(it.Owned ? " (sahipli)" : "")}");
                _pickedAt = now;
                _pickedOff = new Point(lies.X - me.X, lies.Y - me.Y);
                _nextPickup = now + TimeSpan.FromMilliseconds(400);
            }
            // In a crowd: no walking, a few presses from here, then the fight (taken after it).
            if (crowd && !it.Important)
            {
                SetMoves([], actions);
                if (pressed && ++_itemTries >= CrowdPresses || !pressed && now >= _nextPickup)
                {
                    _lastItem = null;
                    return false;
                }
                return true;
            }
            // Walked straight at it (the keys kept a moment: no shaking), let go once inside the reach.
            var (wx, wy) = AroundMobs(dx, dy, view, lies, actions);
            SetMoves(Towards(wx, wy, Math.Max(h * 0.012, Math.Sqrt(wx * wx + wy * wy) * 0.38), p), actions);
            if (view.Slide == 0)
                _stillSince ??= now;
            else if (view.Slide > 0)
                _stillSince = null;
            if (_stillSince is { } still && now - still >= StuckAfter)
                LeaveItem(it, now, actions, "👁 Eşya alınamadı (yanına gidilemiyor); bir süre bırakıldı.");
            return true;
        }
        // Next to it: the pickup key.
        SetMoves([], actions);
        if (now >= _nextPickup)
        {
            if (_itemTries >= triesMost)
            {
                LeaveItem(it, now, actions, it.Owned
                    ? "👁 Sahipli eşya alınamadı (başkasının); sahiplik kalkınca tekrar denenecek."
                    : "👁 Eşya yanında olunduğu hâlde alınamadı (başkasının olabilir ya da çanta dolu); bir süre bırakıldı.");
                return true;
            }
            actions.Add(new KeyTapAction(p.Keys.Pickup));
            NotePickup(view, $"{(it.Name ?? (it.Reading ? "adı okunan" : "adı okunamayan"))} eşyaya gidilip Z'ye basıldı{(it.Owned ? " (sahipli)" : "")}");
            _itemTries++;
            _pickedAt = now;
            _pickedOff = new Point((int)dx, (int)dy);
            _nextPickup = now + TimeSpan.FromMilliseconds(400);
        }
        return true;
    }

    /// <summary>Why the pickup key was pressed last and what lay near then (told when something to throw comes into the
    /// bag: what to fix next).</summary>
    public (string Text, DateTime At)? LastPickup { get; private set; }

    /// <summary>The key pressed on the way only when nothing to be left lies within this much (of the height) further
    /// than the wanted one: the game took the junk 50 – 60 px off while the wanted one was 27 – 41 px off (2026-12-10:
    /// boots, a sword, a fan, a pelt picked up so, all to be thrown).</summary>
    internal const double EarlyJunkMargin = 0.04;

    private void NotePickup(VisionView view, string why)
    {
        int h = view.State.Height;
        var me = Stands(view.State);
        var near = view.Items.Select(i => (Item: i, D: Distance(Lies(i, h), me))).Where(x => x.D <= h * 0.15).OrderBy(x => x.D).Take(5)
            .Select(x => $"{x.Item.Name ?? (x.Item.Reading ? "adı okunuyor" : "adı okunamadı")}{(x.Item.Skip ? " (bırakılacak)" : "")} {x.D:0} px")
            .ToList();
        LastPickup = ($"{why}; o an yakındaki yazılar: {(near.Count > 0 ? string.Join(", ", near) : "hiç yok")}", DateTime.Now);
    }

    /// <summary>Walking to an item: how near it came this pass (px) and what kept the key from being pressed then.</summary>
    private (double Least, string? Why)? _pass;

    /// <summary>
    /// Walked by the item within the key's reach and on away, no key pressed: why, in the log (the user 2026-12-13: "3-4
    /// kez üzerinden geçti, alamadı; ben geçerken Z'ye bastım aldı"; nothing was told of it, the nights' checks missed it).
    /// </summary>
    private void PassedBy(ScreenItem it, double d, int h, ScreenItem? blocker, bool justPressed, List<BotAction> actions)
    {
        if (d <= h * PressNear)
        {
            // (The reason at the nearest point, not one from further off: 2026-12-13 05:09 "en yakın 22 px … 30 px'e kadar
            // yaklaşılması bekleniyordu".)
            string? why = blocker is { } b ? $"yanında {(b.Skip ? "atılacak eşya" : "adı okunmakta olan eşya")} vardı ({b.Name ?? "adı okunamayan"})"
                : d > h * EarlyPress ? $"Z için {h * EarlyPress:0} px'e kadar yaklaşılması bekleniyordu"
                : justPressed ? "Z'ye az önce basılmıştı, yeniden basmak için bekleniyordu" : null;
            if (_pass is not { } was || d < was.Least)
                _pass = (d, why);
            else if (why != null && was.Why == null)
                _pass = (was.Least, why);
            return;
        }
        if (_pass is { } passed && d > passed.Least + h * 0.03)
        {
            _pass = null;
            if (passed.Why != null)
                actions.Add(new NoteAction($"👁 Eşyanın yanından geçildi ({it.Name ?? "adı okunamayan"}, en yakın {passed.Least:0} px), Z'ye basılmadı: {passed.Why}."));
        }
    }

    /// <summary>The followed item's distance last tick (px; null: not walking to one).</summary>
    private double? _lastDItem;
    /// <summary>Right by the item: the pickup key pressed again this soon after the last press.</summary>
    internal static readonly TimeSpan PressAgain = TimeSpan.FromMilliseconds(200);

    /// <summary>The chat said an item tried isn't the character's (taken at the next look at the items).</summary>
    private volatile bool _notMine;
    internal void NotMine() => _notMine = true;

    /// <summary>The chat said the item tried doesn't fit the bag (taken at the next look at the items).</summary>
    private volatile bool _noRoom;
    internal void NoRoom() => _noRoom = true;
    /// <summary>Names that didn't fit the bag: not gone for till room is made (or this long).</summary>
    private readonly Dictionary<string, TimeSpan> _noRoomNames = [];
    internal static readonly TimeSpan NoRoomFor = TimeSpan.FromMinutes(10);
    /// <summary>Room made in the bag (thrown, sold): the items that didn't fit tried again.</summary>
    internal void RoomMade() { lock (_noRoomNames) _noRoomNames.Clear(); }
    private bool Fits(ScreenItem i) => i.Name is not { } n || FitsName(n);
    private bool FitsName(string n) { lock (_noRoomNames) return !_noRoomNames.ContainsKey(n); }

    /// <summary>The item walked to last seen then; its name gone a moment is waited for this long.</summary>
    private TimeSpan _itemSeenAt;
    internal static readonly TimeSpan ItemLostWait = TimeSpan.FromSeconds(1);
    /// <summary>An item followed lost this near the character (of the height): its name likely under another; waited for
    /// <see cref="HiddenWait"/>.</summary>
    internal const double HiddenNear = 0.1;
    internal static readonly TimeSpan HiddenWait = TimeSpan.FromSeconds(1.5);

    /// <summary>Walking to an item (nothing else that uses the game started meanwhile: a window, a skill).</summary>
    public bool Picking => _lastItem != null || _seeking != null;

    /// <summary>A point of the item's name no other name on the ground covers and no mob is by (its middle first, then
    /// towards its ends): a click on a mob there goes for the mob (the user: "tıkladığı anda ters yöne hareket ediyor").</summary>
    internal static Point? FreePoint(ScreenItem it, VisionView view)
    {
        var r = it.Label;
        int h = view.State.Height, pad = Math.Max(2, h / 200), edge = Math.Max(2, r.Height / 5);
        // The middle row first; a name half under another (a pile) clicked by its free edge.
        foreach (int y in new[] { r.Top + r.Height / 2, r.Top + edge, r.Bottom - 1 - edge })
        foreach (double f in new[] { 0.5, 0.3, 0.7, 0.15, 0.85 })
        {
            var pt = new Point(r.Left + (int)Math.Round(r.Width * f), y);
            // Not right by another name either (seen 2026-12-10 22:49: the yang's name half under a junk armour's, clicked
            // 2 px off its box; the game took the armour).
            if (view.Items.Any(i => i.Label != r && Rectangle.Inflate(i.Label, pad, pad).Contains(pt)))
                continue;
            if (view.Mobs.Any(m => Rectangle.Inflate(m.Label, pad, pad).Contains(pt) || Distance(m.Body, pt) <= h * MobClear))
                continue;
            return pt;
        }
        return null;
    }

    /// <summary>Where the pointer is put after a click on an item: left over the items the game showed one's box (owner,
    /// name) for a minute over the names by it (seen: a yang by it not taken all that while). The top edge's middle.</summary>
    internal static Point Aside(GameState state) => new(state.Width / 2, Math.Max(3, state.Height / 100));

    /// <summary>This many mobs round the character (<see cref="NearRing"/>) in a fight: a crowd.</summary>
    internal const int CrowdMobs = 3;
    /// <summary>In a crowd: the pickup key pressed this often for an item within its reach, then the fight.</summary>
    internal const int CrowdPresses = 2;
    private bool _crowdTold;

    private static bool Surrounded(VisionView view)
    {
        var feet = Feet(view.State);
        return view.Mobs.Count(m => Distance(m.Body, feet) <= view.State.Height * NearRing) >= CrowdMobs;
    }

    /// <summary>No click this near a mob's body (of the height).</summary>
    internal const double MobClear = 0.07;

    private void LeaveItem(ScreenItem it, TimeSpan now, List<BotAction> actions, string note)
    {
        // An important one tried again soon.
        _leftItems.Add((it.Spot, now + TimeSpan.FromSeconds(it.Important ? 15 : it.Owned ? 30 : 60)));
        if (it.Important)
            note = $"⭐ Önemli eşya ({it.Name}) alınamadı: " + note.Replace("👁 ", "") + " Az sonra yeniden denenecek.";
        // Which one, in the log (what was missed counted: the user 2026-12-14).
        else if (note.StartsWith("👁 Eşya ", StringComparison.Ordinal))
            note = $"👁 Eşya ({it.Name ?? "adı okunamayan"}) " + note["👁 Eşya ".Length..];
        _lastItem = null;
        _stillSince = null;
        SetMoves([], actions);
        actions.Add(new NoteAction(note));
    }

    /// <summary>Where an item lies: right over its name (seen: the game writes the name under the item).</summary>
    private static Point Lies(ScreenItem item, int h) => new(item.Spot.X, item.Label.Top - h * 8 / 1000);

    /// <summary>
    /// The mob nearest the character by its name: walked to with the direction keys, hit with the attack key once
    /// next to it. The same mob is followed tick to tick (the one nearest where it was).
    /// </summary>
    private bool Approach(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions, bool bar, bool pulling = false, bool hit = false)
    {
        int h = view.State.Height;
        var me = Feet(view.State);
        var free = view.Mobs.Select(m => m.Body).Where(b => !_triedMobs.Any(t => Distance(t.Spot, b) <= h * 0.05)).ToList();
        // Gathering: after the first, the mobs not with the character yet (those round it are the ones touched, following).
        // (The same mobs the group counts on: Gatherable.)
        var pick = pulling ? Gatherable(view, me, h, now, p, any: _touched == 0, hit).ToList()
            : free.Where(b => hit && Distance(b, me) <= h * 0.25 || InArea(b, view, p) && !TowardsBad(b, view)).ToList(); // hit: those at hand fought, none run after out of the area
        Point? goal = null;
        if (_goal is Point was)
        {
            goal = free.Where(b => Distance(b, was) <= h * 0.08).OrderBy(b => Distance(b, was)).Cast<Point?>().FirstOrDefault();
            // Hitting a Metin stone, its bar up: stayed on it (it doesn't move), its name under the mobs' or not, no mob
            // by it taken for it (the user 2026-12-12: "yukarıdaki hedef kısmından takip etsin canını").
            if (_goalMetin && _nearSince != null && bar)
                goal = was;
        }
        // A Metin stone to break: gone to before any mob (the one hit now left), then hit till it breaks.
        if (_metin is Point stone && !(_goalMetin && goal is Point on && Distance(on, stone) <= h * 0.08))
        {
            goal = stone;
            _goalSince = now;
            _nearSince = null;
            _goalHadBar = false;
            _stillSince = null;
            if (_attackHeld)
            {
                actions.Add(new KeyUpAction(p.Keys.Attack));
                _attackHeld = false;
            }
            actions.Add(new NoteAction("🪨 Metin taşı görüldü: önce o kırılacak (bu sırada mob toplanmıyor)."));
        }
        // Hitting it and its name gone a moment (dying, behind something): waited for (killed after a second).
        // (A stone's bar gone: waited for there till it is told broken or not.)
        if (goal == null && _goal != null && _nearSince != null && (now - _goalSeenAt < TimeSpan.FromSeconds(1.2) || _metinBarGoneAt != null))
            return true;
        if (goal == null)
        {
            goal = pick.OrderBy(b => Distance(b, me)).Cast<Point?>().FirstOrDefault();
            if (goal is null)
                return false;
            _goalSince = now;
            _nearSince = null;
            _goalHadBar = bar;
            _stillSince = null;
        }
        var at = goal.Value;
        _goal = at;
        _goalMetin = view.Mobs.Any(m => m.Metin && Distance(m.Body, at) <= h * 0.05) || _goalMetin && _nearSince != null;
        _goalSeenAt = now;
        double dx = at.X - me.X, dy = at.Y - me.Y;
        if (Math.Sqrt(dx * dx + dy * dy) > h * AttackReach)
        {
            // On the way.
            _nearSince = null;
            if (_attackHeld)
            {
                actions.Add(new KeyUpAction(p.Keys.Attack));
                _attackHeld = false;
            }
            var (wx, wy) = AroundMobs(dx, dy, view, at, actions);
            SetMoves(Towards(wx, wy, h * 0.03, p), actions);
            Enter(pulling ? BotPhase.Gathering : BotPhase.Moving, now);
            if (view.Slide == 0)
                _stillSince ??= now;
            else if (view.Slide > 0)
                _stillSince = null;
            if (_stillSince is { } still && now - still >= StuckAfter)
            {
                _triedMobs.Add((at, now + TimeSpan.FromSeconds(30)));
                _goal = null;
                Release(actions, p);
                Unstick(view, now, p, actions, "moba yürüyemiyor (ekranda zemin kaymıyor)");
            }
            else if (now - _goalSince >= (_goalMetin ? MetinReachMost : ReachMost))
            {
                _triedMobs.Add((at, now + TimeSpan.FromSeconds(30)));
                _goal = null;
                Release(actions, p);
                actions.Add(new NoteAction(_goalMetin
                    ? $"🪨 Metin taşına {MetinReachMost.TotalSeconds:0} sn'de varılamadı; bir süre bırakıldı."
                    : $"👁 Moba {ReachMost.TotalSeconds:0} sn'de varılamadı; başkasına geçiliyor."));
            }
            return true;
        }
        // Next to it: hit.
        SetMoves([], actions);
        if (!_attackHeld)
        {
            actions.Add(new KeyDownAction(p.Keys.Attack));
            _attackHeld = true;
        }
        _nearSince ??= now;
        // The way to it timed from the last time by it (2026-12-13 03:39: a stone hit 75 s, a step off it, at once "30 sn'de
        // varılamadı" and left with its hp 88%).
        _goalSince = now;
        if (pulling && Touched(at, now))
            return true;
        Enter(pulling ? BotPhase.Gathering : bar ? BotPhase.Fighting : BotPhase.Searching, now);
        if (!bar && !_goalHadBar && now - _nearSince >= NoBarMost)
        {
            // Hit a while, no bar ever: left a while.
            _triedMobs.Add((at, now + TimeSpan.FromSeconds(30)));
            _goal = null;
            Release(actions, p);
        }
        return true;
    }

    /// <summary>Hitting a mob that never showed a bar, and its name is gone a moment: killed.</summary>
    private bool GoalGone(VisionView view, TimeSpan now)
    {
        if (_goal is not Point was || _nearSince == null || _goalHadBar)
            return false;
        int h = view.State.Height;
        if (view.Mobs.Any(m => Distance(m.Body, was) <= h * 0.08))
            return false;
        // (A Metin stone's name is often under the mobs' round it: longer.)
        if (now - _goalSeenAt < (_goalMetin ? TimeSpan.FromSeconds(4) : TimeSpan.FromSeconds(1)))
            return false;
        return true;
    }

    private TimeSpan? _metinBarGoneAt;

    /// <summary>Hitting a Metin stone, its bar gone: true while not taken as broken (gone a short while, or gone with
    /// much HP left: lost, hit on).</summary>
    private bool MetinBarLost(TimeSpan now, List<BotAction> actions)
    {
        if (!_goalMetin || _goal == null)
            return false;
        _metinBarGoneAt ??= now;
        if (now - _metinBarGoneAt.Value < MetinBarGoneWait)
            return true;
        _metinBarGoneAt = null;
        if (_targetLow <= MetinBrokenBelow)
            return false;
        _barSeen = false;
        actions.Add(new NoteAction($"🪨 Metin taşının can çubuğu kayboldu (canı %{_targetLow * 100:0}); kırılmadı, vurmaya devam."));
        return true;
    }

    private void Killed(TimeSpan now, BotProfile p, List<BotAction> actions)
    {
        Release(actions, p);
        if (_goalMetin && _goal != null)
            actions.Add(new NoteAction("🪨 Metin taşı kırıldı."));
        _goalMetin = false;
        Kills++;
        _barSeen = false;
        _goal = null;
        _nearSince = null;
        _lastItem = null;
        Enter(BotPhase.Looting, now);
        _pickupTaps = 0;
    }

    /// <summary>The direction keys towards a way on screen (up the screen: forward).</summary>
    internal static HashSet<Keys> Towards(double dx, double dy, double dead, BotProfile p)
    {
        var keys = new HashSet<Keys>();
        if (dx > dead) keys.Add(p.Keys.MoveRight);
        if (dx < -dead) keys.Add(p.Keys.MoveLeft);
        if (dy > dead) keys.Add(p.Keys.MoveBack);
        if (dy < -dead) keys.Add(p.Keys.MoveForward);
        return keys;
    }

    private void SetMoves(HashSet<Keys> wanted, List<BotAction> actions)
    {
        // Walking one way, another wanted a moment later: the keys kept a little (no shaking left-right-forward-back,
        // seen when the goal's place on screen wavers). Stopping is at once.
        if (wanted.Count > 0 && _moves.Count > 0 && !_moves.SetEquals(wanted) && _now - _movesChangedAt < KeepKeys
            && _now >= _movesChangedAt)
            return;
        foreach (var key in _moves.Where(k => !wanted.Contains(k)).ToList())
        {
            actions.Add(new KeyUpAction(key));
            _moves.Remove(key);
            _movesChangedAt = _now;
        }
        foreach (var key in wanted)
            if (_moves.Add(key))
            {
                actions.Add(new KeyDownAction(key));
                _movesChangedAt = _now;
            }
    }

    /// <summary>The direction keys kept at least this long before turning another way.</summary>
    internal static readonly TimeSpan KeepKeys = TimeSpan.FromMilliseconds(300);

    /// <summary>This tick's time (for what's done in helpers without it).</summary>
    private TimeSpan _now;

    /// <summary>No mob in sight: the camera turned to look round, and every third time a few steps forward.</summary>
    private void Roam(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions)
    {
        if (Phase == BotPhase.Moving)
        {
            // Walking forward, the ground still: stuck at something.
            if (view.Slide == 0)
                _stillSince ??= now;
            else if (view.Slide > 0)
                _stillSince = null;
            if (_stillSince is { } still && now - still >= StuckAfter)
            {
                Unstick(view, now, p, actions, "ileri yürüyemiyor (ekranda zemin kaymıyor)");
                return;
            }
        }
        if (now < _nextRoam)
            return;
        _movesChangedAt = now;
        if (_roams++ % 3 == 2)
        {
            actions.Add(new KeyHoldAction(p.Keys.MoveForward, p.MoveHoldMs * 2));
            if (Phase != BotPhase.Moving)
                _stillSince = null;
            Enter(BotPhase.Moving, now);
            _nextRoam = now + TimeSpan.FromMilliseconds(p.MoveHoldMs * 2 + 300);
        }
        else
        {
            actions.Add(new KeyHoldAction(p.Keys.RotateCamera, p.RotateHoldMs));
            CameraTurned(now);
            Enter(BotPhase.Turning, now);
            _stillSince = null;
            _nextRoam = now + TimeSpan.FromMilliseconds(p.RotateHoldMs + 900);
        }
    }

    /// <summary>Times caught walking (the heat map counts where).</summary>
    internal int Stucks { get; private set; }

    private void Unstick(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions, string why)
    {
        // Nothing put on the map (the obstacles are the user's: mobs holding the character were marked again and again).
        Stucks++;
        actions.Add(new NoteAction($"👁 Takıldı: {why}; geri çekilip başka yöne dönülüyor."));
        actions.Add(new KeyHoldAction(p.Keys.MoveBack, 700));
        actions.Add(new KeyHoldAction(p.Keys.RotateCamera, p.RotateHoldMs * 2));
        CameraTurned(now);
        // The mob it couldn't get to: left a while.
        if (_barSeen)
            Abandon(view, now);
        _stillSince = null;
        _nextRoam = now + TimeSpan.FromMilliseconds(1500);
        Enter(BotPhase.Turning, now);
    }

    /// <summary>The target given up: the mob nearest the middle (the selected one, most likely) not clicked again for
    /// a while, its bar not followed till another is selected.</summary>
    private void Abandon(VisionView view, TimeSpan now)
    {
        if (Nearest(view.Mobs.Select(m => m.Body), view.State) is Point spot)
            _triedMobs.Add((spot, now + TimeSpan.FromSeconds(30)));
        _abandoned = view.State.TargetHp ?? 0;
        _abandonedAt = now;
        _barSeen = false;
        _goal = null;
        Enter(BotPhase.Searching, now);
    }

    private double? _abandoned;
    private TimeSpan _abandonedAt;

    private void Release(List<BotAction> actions, BotProfile p)
    {
        SetMoves([], actions);
        if (!_attackHeld)
            return;
        actions.Add(new KeyUpAction(p.Keys.Attack));
        _attackHeld = false;
    }

    private void Enter(BotPhase phase, TimeSpan now)
    {
        if (Phase != phase)
            _since = now;
        Phase = phase;
    }

    /// <summary>Where the character stands on screen (the camera follows it: the middle).</summary>
    private static Point Middle(GameState state) => new(state.Width / 2, state.Height / 2);

    /// <summary>Where the character's feet are (a little under the middle; a mob's body is under its name too).</summary>
    private TimeSpan _censusAt;

    /// <summary>Every 20 s while farming: how many mobs on screen, how many in the area, how many round the
    /// character, how many it may go to (to see why it fights few while many stand by).</summary>
    private void Census(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions)
    {
        if (now - _censusAt < TimeSpan.FromSeconds(20) || _start != StartStep.Done || _trip != null)
            return;
        _censusAt = now;
        int h = view.State.Height;
        var me = Feet(view.State);
        var bodies = view.Mobs.Select(m => m.Body).ToList();
        int near = bodies.Count(b => Distance(b, me) <= h * NearRing);
        int inside = bodies.Count(b => InArea(b, view, p));
        int bad = bodies.Count(b => InArea(b, view, p) && TowardsBad(b, view));
        int tried = bodies.Count(b => _triedMobs.Any(t => Distance(t.Spot, b) <= h * 0.05));
        int go = Gatherable(view, me, h, now, p, any: true).Count();
        string pull = _pull switch { PullState.Pulling => "topluyor", PullState.Fighting => "kesiyor", _ => "boşta" };
        string scale = _mapPerScreen is double k ? $"ekran ≈ {k * h / MinimapTracker.PixelsPerMetre(h):0} m" : "ekran ölçüsü bilinmiyor";
        actions.Add(new NoteAction($"🔎 Ekranda {bodies.Count} mob: {near} yanında, {inside} alanın içinde ({bad} takılma noktası yönünde, {tried} bırakılmış), {go} tanesine gidilebilir · {pull} (hedef {_pullWant}) · {scale}"
            + (_home is null || view.Map is null ? " · küçük harita okunmuyor" : !HeadingKnown ? " · yön bilinmiyor" : "")));
    }

    private static Point Feet(GameState state) => new(state.Width / 2, state.Height * 52 / 100);

    /// <summary>Where the character stands on the ground: the middle of the ring under it (seen on the farm screens at
    /// 50,4 % of the height, its name at 49,7 %; 54 % before made it go past the items and the key take others).</summary>
    private static Point Stands(GameState state) => new(state.Width / 2, (int)Math.Round(state.Height * StandsAt));
    internal const double StandsAt = 0.505;

    private static Point? Nearest(IEnumerable<Point> spots, GameState state)
    {
        var middle = Middle(state);
        Point? best = null;
        double bestD = double.MaxValue;
        foreach (var s in spots)
            if (Distance(s, middle) is var d && d < bestD)
                (best, bestD) = (s, d);
        return best;
    }

    private static double Distance(Point a, Point b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
}
