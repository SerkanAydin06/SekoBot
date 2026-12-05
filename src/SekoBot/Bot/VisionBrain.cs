using SekoBot.Config;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>What the picture shows this tick: the bars (in <paramref name="State"/>), the mobs and items by their names,
/// and how far the ground slid in the last second (null: not known).</summary>
internal sealed record VisionView(GameState State, IReadOnlyList<ScreenMob> Mobs, IReadOnlyList<ScreenItem> Items, double? Slide);

/// <summary>
/// Farming from the picture alone (no memory): the user's test of playing only by what is on screen.
/// <list type="bullet">
/// <item>The nearest mob by its name is clicked; while the target bar shows, the attack key is held.</item>
/// <item>HP / MP potions by the character's own bars; the skills by the keys and timers set for them.</item>
/// <item>After a kill: the pickup key, then the items lying near by their names (free ones; one still someone's is
/// tried once — most near us are from our own kills; not taken, it is someone else's and is left a while).</item>
/// <item>Stuck: the ground doesn't slide while the character should walk (the target's bar doesn't go down
/// either): it steps back and turns.</item>
/// <item>The HP bar empty: dead — no reviving from the picture yet; the bot stops.</item>
/// </list>
/// No map, farm area, bag, selling or player watch: those need memory.
/// </summary>
internal sealed class VisionBrain(Func<BotProfile> profile)
{
    /// <summary>A target whose bar doesn't go down this long is given up (can't be reached).</summary>
    internal static readonly TimeSpan GiveUpTarget = TimeSpan.FromSeconds(10);
    /// <summary>The HP bar empty this long: dead.</summary>
    internal static readonly TimeSpan DeadAfter = TimeSpan.FromSeconds(2);
    /// <summary>The ground still this long while it should walk: stuck.</summary>
    internal static readonly TimeSpan StuckAfter = TimeSpan.FromSeconds(4);
    /// <summary>Items farther from the character than this (of the height) aren't gone for.</summary>
    internal const double ItemReach = 0.3;
    private static readonly TimeSpan Never = TimeSpan.FromDays(-1);

    public BotPhase Phase { get; private set; } = BotPhase.Stopped;
    public int Kills { get; private set; }

    private bool _attackHeld;
    private TimeSpan _since, _hpPotionAt = Never, _mpPotionAt = Never, _nextPickup, _nextItemClick, _nextRoam, _targetLowAt;
    private TimeSpan? _emptySince, _noBarsSince, _stillSince;
    private double _targetLow;
    private int _pickupTaps, _roams, _itemTries;
    private Point? _lastItem;
    private TaskCompletionSource<bool>? _pending;
    private TimeSpan _pendingAt;
    private TimeSpan[] _skillAt = [];
    /// <summary>Mobs clicked lately (their spot) and items left a while: not tried again at once.</summary>
    private readonly List<(Point Spot, TimeSpan Until)> _triedMobs = [], _leftItems = [];

    public void Start(TimeSpan now)
    {
        Phase = BotPhase.Searching;
        _since = now;
        _attackHeld = false;
        _pending = null;
        _emptySince = _noBarsSince = _stillSince = null;
        _triedMobs.Clear();
        _leftItems.Clear();
        // The skills: each at once, then by its timer.
        _skillAt = new TimeSpan[profile().Keys.Skills.Length];
        Array.Fill(_skillAt, now);
    }

    public void Stop() => Phase = BotPhase.Stopped;

    public List<BotAction> Tick(VisionView view)
    {
        var p = profile();
        var state = view.State;
        var now = state.Time;
        var actions = new List<BotAction>();
        if (Phase == BotPhase.Stopped)
            return actions;
        _triedMobs.RemoveAll(t => t.Until <= now);
        _leftItems.RemoveAll(t => t.Until <= now);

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

        // Dead: the HP bar empty a moment (not one frame of a hit).
        if (hp <= 0.005)
        {
            _emptySince ??= now;
            if (now - _emptySince >= DeadAfter)
            {
                Release(actions, p);
                actions.Add(new StopAction("ekrana göre karakter öldü (can barı boş); görüntüden oynarken yeniden doğma henüz yok"));
            }
            return actions;
        }
        _emptySince = null;

        Potions(state, hp, p, actions);
        Skills(now, p, actions);

        // A mob clicked a moment ago: its answer (selected or not) is waited for.
        if (_pending is { } pending && !pending.Ended() && now - _pendingAt < TimeSpan.FromSeconds(3))
            return actions;
        _pending = null;

        // A target given up stays selected (its bar shows) until another mob is clicked: not fought again.
        if (_abandoned is double left && (!state.HasTarget || now - _abandonedAt > TimeSpan.FromSeconds(20)
                                          || Math.Abs((state.TargetHp ?? 0) - left) > 0.03))
            _abandoned = null;
        if (state.HasTarget && _abandoned == null)
        {
            Fight(view, now, p, actions);
            return actions;
        }
        if (Phase == BotPhase.Fighting)
        {
            // The target's bar gone: killed.
            Release(actions, p);
            Kills++;
            Enter(BotPhase.Looting, now);
            _pickupTaps = 0;
        }
        if (p.PickUpDrops && Loot(view, now, p, actions))
            return actions;
        if (Search(view, now, actions))
            return actions;
        Roam(view, now, p, actions);
        return actions;
    }

    private void Potions(GameState state, double hp, BotProfile p, List<BotAction> actions)
    {
        var gap = TimeSpan.FromMilliseconds(Math.Max(500, p.PotionCooldownMs));
        if (hp < p.PotionHpBelow && state.Time - _hpPotionAt >= gap)
        {
            actions.Add(new KeyTapAction(p.Keys.HpPotion));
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

    private void Fight(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions)
    {
        double target = view.State.TargetHp ?? 0;
        if (Phase != BotPhase.Fighting)
        {
            Enter(BotPhase.Fighting, now);
            _targetLow = target;
            _targetLowAt = now;
            _stillSince = null;
        }
        if (!_attackHeld)
        {
            actions.Add(new KeyDownAction(p.Keys.Attack));
            _attackHeld = true;
        }
        if (target < _targetLow - 0.005)
        {
            _targetLow = target;
            _targetLowAt = now;
            _stillSince = null;
            return;
        }
        // Not hurting it: on the way to it (the ground slides) is fine for a while; standing, it is stuck.
        if (view.Slide == 0)
            _stillSince ??= now;
        else if (view.Slide > 0)
            _stillSince = null;
        if (_stillSince is { } still && now - still >= StuckAfter)
        {
            Release(actions, p);
            Unstick(view, now, p, actions, "hedefe gidemiyor (ekranda zemin kaymıyor, hedefin canı düşmüyor)");
            return;
        }
        if (now - _targetLowAt >= GiveUpTarget)
        {
            Release(actions, p);
            actions.Add(new NoteAction($"👁 Hedefin canı {GiveUpTarget.TotalSeconds:0} sn'dir düşmüyor; başka moba geçiliyor."));
            // The mob nearest the middle (the one selected, most likely) isn't clicked again for a while.
            Abandon(view, now);
        }
    }

    /// <summary>After a kill: the pickup key a few times, then the items near by their names.</summary>
    private bool Loot(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions)
    {
        int h = view.State.Height;
        if (Phase == BotPhase.Looting && _pickupTaps < 3 && now >= _nextPickup)
        {
            actions.Add(new KeyTapAction(p.Keys.Pickup));
            _pickupTaps++;
            _nextPickup = now + TimeSpan.FromMilliseconds(450);
            return true;
        }
        var middle = Middle(view.State);
        var item = view.Items
            .Where(i => Distance(i.Spot, middle) <= h * ItemReach && !_leftItems.Any(l => Distance(l.Spot, i.Spot) <= h * 0.04))
            .OrderBy(i => Distance(i.Spot, middle)).Cast<ScreenItem?>().FirstOrDefault();
        if (item is { } it && now >= _nextItemClick)
        {
            _itemTries = _lastItem is Point last && Distance(last, it.Spot) <= h * 0.04 ? _itemTries + 1 : 0;
            _lastItem = it.Spot;
            // Still lying there after trying: someone else's (still owned), or it can't be got to.
            if (_itemTries >= (it.Owned ? 1 : 2))
            {
                _leftItems.Add((it.Spot, now + TimeSpan.FromSeconds(it.Owned ? 30 : 60)));
                _lastItem = null;
                actions.Add(new NoteAction(it.Owned
                    ? "👁 Sahipli eşya alınamadı (başkasının); sahiplik kalkınca tekrar denenecek."
                    : "👁 Eşya alınamadı (yanına gidilemiyor); bir süre bırakıldı."));
                return true;
            }
            actions.Add(new ClickAction(it.Spot));
            Enter(BotPhase.Looting, now);
            _nextItemClick = now + TimeSpan.FromMilliseconds(2500);
            // Walked to it: the pickup key once more there.
            _pickupTaps = 2;
            _nextPickup = now + TimeSpan.FromMilliseconds(1500);
            return true;
        }
        // Still picking (walking to an item, the last taps).
        return Phase == BotPhase.Looting && (now < _nextItemClick || _pickupTaps < 3);
    }

    /// <summary>The mob nearest the character by its name: clicked (the input checks the target bar shows).</summary>
    private bool Search(VisionView view, TimeSpan now, List<BotAction> actions)
    {
        int h = view.State.Height;
        var free = view.Mobs.Select(m => m.Body).Where(b => !_triedMobs.Any(t => Distance(t.Spot, b) <= h * 0.05));
        if (Nearest(free, view.State) is not Point body)
            return false;
        _pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingAt = now;
        actions.Add(new FindTargetAction(body) { Completion = _pending });
        // Missed (nothing selected): another one next; this one again a little later.
        _triedMobs.Add((body, now + TimeSpan.FromSeconds(4)));
        Enter(BotPhase.Searching, now);
        return true;
    }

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
            Enter(BotPhase.Turning, now);
            _stillSince = null;
            _nextRoam = now + TimeSpan.FromMilliseconds(p.RotateHoldMs + 900);
        }
    }

    private void Unstick(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions, string why)
    {
        actions.Add(new NoteAction($"👁 Takıldı: {why}; geri çekilip başka yöne dönülüyor."));
        actions.Add(new KeyHoldAction(p.Keys.MoveBack, 700));
        actions.Add(new KeyHoldAction(p.Keys.RotateCamera, p.RotateHoldMs * 2));
        // The mob it couldn't get to: left a while.
        if (Phase == BotPhase.Fighting)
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
        Enter(BotPhase.Searching, now);
    }

    private double? _abandoned;
    private TimeSpan _abandonedAt;

    private void Release(List<BotAction> actions, BotProfile p)
    {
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
