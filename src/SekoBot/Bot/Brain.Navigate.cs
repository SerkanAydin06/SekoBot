using SekoBot.Config;
using SekoBot.Memory;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// Walk mode: the camera looks straight down (G) and is zoomed out (F), so the character is
/// always in the middle of the screen; the mobs come from memory, placed on screen with the camera.
/// The bot walks with W/A/S/D towards the nearest mob and holds Space once it is next to
/// the character, still steering with W/A/S/D while attacking; when nothing is left nearby
/// it picks up loot and walks to the next one. Z is tapped all the time, and G/F are held
/// again every half minute — all next to walking and attacking, nothing ever waits.
/// </summary>
internal sealed partial class Brain
{
    private readonly HashSet<Keys> _heldMoves = [];
    /// <summary>Keys pressed for a while next to everything else (camera G/F, turning E).</summary>
    private readonly List<TimedKey> _timed = [];
    private bool _attackHeld, _wasFighting;
    private TimeSpan _tickTime;
    private double _lootJitter = 1;
    private TimeSpan _pauseUntil = Never, _lastSeen = Never, _lastLootTap = Never, _lastKeyRefresh = Never;
    private TimeSpan _movingSince = Never, _lastCameraSetup = Never;
    private bool _waitingForNavigation;
    /// <summary>Centre of the crowd being walked to (kept between ticks so the bot doesn't dither).</summary>
    private Point? _crowdTarget, _lastCrowd;


    private sealed class TimedKey(Keys key, TimeSpan start, TimeSpan end)
    {
        public Keys Key { get; } = key;
        public TimeSpan Start { get; } = start;
        public TimeSpan End { get; } = end;
        public bool Down { get; set; }
    }

    private void ResetNavigation()
    {
        _heldMoves.Clear();
        _timed.Clear();
        _attackHeld = _wasFighting = false;
        _pauseUntil = _lastSeen = _lastLootTap = _lastKeyRefresh = _movingSince = _lastCameraSetup = Never;
        _waitingForNavigation = false;
        _firstPickup = null;
        _crowdTarget = _lastCrowd = null;
        _targetId = 0;
        _toHotspot = false;
        _trackedHotspot = _idleGoal = null;
        _hotspotRetryAt = _idleGoalUntil = _idleNextMove = Never;
        _atFarmSpot = _travelNoted = _travelLate = false;
        Traveling = false;
        _travelSince = Never;
        ResetPull();
        _dropId = 0;
        _unreachable.Clear();
        _approachId = 0;
        _approachSince = _approachLast = Never;
        _dropTrying = TimeSpan.Zero;
        _dropTriedAt = Never;
        _specialNoted = false;
        _dropSince = _lastDropTap = Never;
        _ignoredDrops.Clear();
        _noRoomDrops.Clear();
        _farTold.Clear();
        _dropIs.Clear();
        _sidestepUntil = _notMovingSince = _walkStartedAt = _blockCheckedAt = _attackReleasedAt = Never;
        _sidestepKeys = [];
        _sidesteps = 0;
        _pinnedAt = null;
        _pinnedSince = _pinnedLast = Never;
        _cameraMoved = false;
        _stillAt = null;
        _stillSince = _cameraAt = Never;
        _cameraTries = 0;
        ResetLeash();
        ResetTerrain();
    }

    /// <summary>Press <paramref name="key"/> from <paramref name="start"/> for <paramref name="ms"/> without blocking anything else.</summary>
    private void PressFor(Keys key, TimeSpan start, int ms) => _timed.Add(new TimedKey(key, start, start + Ms(ms)));

    private void RunTimedKeys(TimeSpan now, List<BotAction> actions, bool refresh)
    {
        foreach (var t in _timed.ToList())
        {
            if (!t.Down && now >= t.Start)
            {
                actions.Add(new KeyDownAction(t.Key));
                t.Down = true;
            }
            else if (t.Down && now < t.End && refresh)
            {
                actions.Add(new KeyDownAction(t.Key));
            }
            if (t.Down && now >= t.End)
            {
                actions.Add(new KeyUpAction(t.Key));
                _timed.Remove(t);
            }
        }
    }

    /// <summary>Let go of camera/turn keys that are being held and forget the pending ones.</summary>
    private void ReleaseTimedKeys(List<BotAction> actions)
    {
        foreach (var t in _timed.Where(t => t.Down))
            actions.Add(new KeyUpAction(t.Key));
        _timed.Clear();
    }

    /// <summary>How the camera looked once it was set (angle, distance to the character); null until known.</summary>
    private (double Pitch, double Distance)? _cameraSet;
    /// <summary>The camera counts as moved beyond this much (degrees, share of the distance).</summary>
    internal const double CameraPitchTolerance = 8, CameraDistanceTolerance = 0.15;

    /// <summary>
    /// A moment after the camera keys were let go: read back from memory. Not fully down from afar yet (the keys didn't
    /// take: a game just opened, seen on ProTuva and after a restart): pressed again, up to <see cref="CameraTries"/>
    /// times; then left as it is (the user may want it so) and said so.
    /// </summary>
    private void NoteCamera(GameState state, TimeSpan now, List<BotAction> actions)
    {
        if (_cameraSet != null || _timed.Count > 0 || now - _lastCameraSetup < Ms(4000) ||
            state.Camera is not CameraView camera || state.Position is not Vec3 me)
            return;
        double distance = camera.Location.DistanceXY(me) + Math.Abs(camera.Location.Z - me.Z);
        string seen = $"açı {camera.Pitch:0}°, uzaklık {distance / 100:0.0} m";
        bool full = FullBirdView(camera.Pitch, distance);
        if (!full && _cameraRetries < CameraTries)
        {
            // The keys pressed again right away (before, only the count went up, tick after tick: "10 tries"
            // in 5 seconds with no key pressed, 2026-11-30 after a power cut — the camera stayed at 8.7 m).
            _cameraRetries++;
            ScheduleCamera(_profile(), now);
            return;
        }
        if (full)
            actions.Add(new NoteAction(_cameraGaveUp != Never
                ? $"📷 Kamera sonradan düzeldi: tam yukarıdan ve en uzaktan bakıyor ({seen})."
                : $"📷 Kamera bellekten kontrol edildi: tam yukarıdan ve en uzaktan bakıyor ({seen})."));
        else if (_cameraGaveUp == Never)
            actions.Add(new NoteAction($"📷 Kamera {CameraTries} denemede tam kuş bakışına gelmedi ({seen}); {CameraAgainMs / 60000} dakikada bir yeniden denenecek."));
        _cameraGaveUp = full ? Never : now;
        _cameraRetries = 0;
        _cameraSet = (camera.Pitch, distance);
    }

    /// <summary>When the camera was last left not fully down from afar (tried again later); Never when it is.</summary>
    private TimeSpan _cameraGaveUp = Never;
    /// <summary>The camera not fully set: a new round of tries this often (ms).</summary>
    internal const int CameraAgainMs = 120_000;

    private int _cameraRetries;
    /// <summary>The camera keys pressed again at most this often before the camera is left as it is.</summary>
    internal const int CameraTries = 10;

    /// <summary>Seen from above, zoomed out: about -81° and 1215 units in every game (2026-11-21).</summary>
    internal static bool BirdView(double pitch, double distance) => pitch <= -70 && distance >= 1000;

    /// <summary>All the way: straight down (the game stops near -81°) and zoomed out to its farthest (about 1215).</summary>
    internal static bool FullBirdView(double pitch, double distance) => pitch <= -78 && distance >= 1150;

    /// <summary>The camera isn't as it was set any more (turned, tilted, zoomed in). Not known: yes, set it.</summary>
    private bool CameraMoved(GameState state)
    {
        if (_cameraSet is not { } set || state.Camera is not CameraView camera || state.Position is not Vec3 me)
            return true;
        double distance = camera.Location.DistanceXY(me) + Math.Abs(camera.Location.Z - me.Z);
        return !BirdView(camera.Pitch, distance) && BirdView(set.Pitch, set.Distance) ||
               Math.Abs(camera.Pitch - set.Pitch) > CameraPitchTolerance ||
               set.Distance > 0 && Math.Abs(distance - set.Distance) / set.Distance > CameraDistanceTolerance;
    }

    /// <summary>Look straight down (G), then zoom out (F) — while the bot keeps walking and fighting.</summary>
    private void ScheduleCamera(BotProfile p, TimeSpan now)
    {
        _timed.RemoveAll(t => !t.Down && (t.Key == p.Keys.CameraTop || t.Key == p.Keys.ZoomOut));
        PressFor(p.Keys.CameraTop, now, p.CameraSetupHoldMs);
        PressFor(p.Keys.ZoomOut, now + Ms(p.CameraSetupHoldMs), p.CameraSetupHoldMs);
        _lastCameraSetup = now;
        _cameraSet = null; // noted again once it is set
    }

    private bool _lootOnly;

    /// <summary>
    /// Attack off ("Sadece eşya topla"): nothing is hit (mobs that attack included) and no skill
    /// used; the bot stays in its area and walks to the items lying around and picks them up
    /// (the loot choices apply), else stands still. Potions, fleeing and the area limit still work.
    /// </summary>
    private void LootOnly(GameState state, BotProfile p, List<BotAction> actions)
    {
        var now = state.Time;
        _tickTime = now;
        bool refresh = now - _lastKeyRefresh >= Ms(1000);
        if (refresh)
            _lastKeyRefresh = now;
        if (!_lootOnly)
        {
            _lootOnly = true;
            actions.Add(new NoteAction("Saldırı kapalı: hiçbir moba vurulmuyor, sadece yerdeki eşyalar toplanıyor."));
        }
        SetAttack(false, p, actions, refresh);
        FinishFight(p, actions, now);
        _pulling = false;
        bool tapAround = !p.PickUpDrops || !p.NavigateMode;
        if (tapAround && p.LootEveryMs > 0 && now - _lastLootTap >= Ms(p.LootEveryMs * _lootJitter))
        {
            actions.Add(new KeyTapAction(p.Keys.Pickup));
            LastPickupWhy = "belirli aralıkla (sadece toplama)";
            LastPickupScene = "";
            _lastLootTap = now;
            _lootJitter = 0.8 + 0.4 * _random.NextDouble();
        }
        if (!p.NavigateMode)
            return;
        if (Phase == BotPhase.Setup)
        {
            ScheduleCamera(p, now);
            Enter(BotPhase.Searching, now);
        }
        RunTimedKeys(now, actions, refresh);
        if (now < _sidestepUntil)
        {
            SetMoves(_sidestepKeys, p, actions, refresh);
            return;
        }
        FollowNotes(state, actions);
        if (state.Follow == null && TravelTick(state, p, actions, refresh))
            return;
        // Following someone: they decide where we are, not the start area.
        if (state.Follow == null && LeashTick(state, p, actions, refresh, mobNextToUs: false))
            return;
        double radius = p.AttackRadius * state.Height;
        var special = state.Drops.FirstOrDefault(d => d.Special && !_ignoredDrops.ContainsKey(d.Id));
        if (special.Id != 0 && GoForDrop(state, p, actions, refresh, radius, special))
            return;
        // Their drops first, unless they have walked off: then after them (the items stay a while).
        bool farBehind = FollowDistance(state) is double away && (away > FollowFar || state.Targets.Any(t => t.AttacksMe) && away > FollowGuard);
        if (!farBehind && GoForDrop(state, p, actions, refresh, radius))
            return;
        if (FollowTick(state, p, actions, refresh))
            return;
        if (GoForDrop(state, p, actions, refresh, radius))
            return;
        SetMoves([], p, actions, refresh);
        if (Phase != BotPhase.Searching)
            Enter(BotPhase.Searching, now);
    }

    /// <summary>Following: walk up when further than this (world units, 5 m), stop within <see cref="FollowNear"/>.</summary>
    internal const double FollowStart = 500, FollowNear = 250;
    /// <summary>This far behind (15 m), catching up comes before the items.</summary>
    internal const double FollowFar = 1500;
    /// <summary>Mobs on us: this close to the one followed (1.5 m).</summary>
    internal const double FollowGuard = 150;
    private bool _guardTold;
    private bool _following;
    private string? _followTold;

    private static double? FollowDistance(GameState state) =>
        state.Follow is { } f && state.Position is Vec3 me ? f.Position.DistanceXY(me) : null;

    /// <summary>Walks after the character followed when it got away (it kills, we pick up behind it).</summary>
    private bool FollowTick(GameState state, BotProfile p, List<BotAction> actions, bool refresh)
    {
        if (state.Follow is not { } f || state.Position is not Vec3 me || state.Camera is not CameraView camera)
        {
            _following = false;
            return false;
        }
        double away = f.Position.DistanceXY(me);
        // Mobs on us: right next to the one followed, who kills them (we don't hit back).
        bool hit = state.Targets.Any(t => t.AttacksMe);
        if (away > (hit ? FollowGuard : FollowStart))
            _following = true;
        else if (away < (hit ? FollowGuard * 0.6 : FollowNear))
            _following = false;
        if (hit && _following && !_guardTold)
        {
            _guardTold = true;
            actions.Add(new NoteAction($"Moblar saldırıyor; {f.Name}'ın yanına gidiliyor (o kessin)."));
        }
        else if (!hit)
            _guardTold = false;
        if (!_following)
            return false;
        var (right, up) = camera.ToScreenDirection(f.Position.X - me.X, f.Position.Y - me.Y);
        double sx = right, sy = -up; // screen y grows downwards
        double length = Math.Sqrt(sx * sx + sy * sy);
        if (length <= 0)
            return false;
        SetMoves(Around(state, sx, sy, length * 0.38, p, to: f.Position), p, actions, refresh);
        Did("Takip edilen oyuncunun peşinden gidiliyor");
        if (Phase != BotPhase.Moving)
            Enter(BotPhase.Moving, state.Time);
        _movingSince = Never;
        CheckBlocked(state, p, actions);
        return true;
    }

    private void FollowNotes(GameState state, List<BotAction> actions)
    {
        string? now = state.Follow?.Name;
        if (now == _followTold)
            return;
        if (now != null)
            actions.Add(new NoteAction($"{now} takip ediliyor; onun kestiklerinden düşenler toplanıyor."));
        else if (_followTold != null)
            actions.Add(new NoteAction($"{_followTold} görünmüyor; bulunulan yerde yerdeki eşyalar toplanıyor."));
        _followTold = now;
    }

    private void Navigate(GameState state, BotProfile p, List<BotAction> actions)
    {
        var now = state.Time;
        _tickTime = now;
        // Re-send held keys every second: restores them if the game lost focus meanwhile.
        bool refresh = now - _lastKeyRefresh >= Ms(1000);
        if (refresh)
            _lastKeyRefresh = now;

        // Nothing here ever stops the bot: camera keys, turning and loot run alongside.
        if (Phase == BotPhase.Setup)
        {
            _cameraRetries = 0;
            _cameraGaveUp = Never;
            ScheduleCamera(p, now);
            Enter(BotPhase.Searching, now);
        }
        else if (p.CameraRefreshMs > 0 && now - _lastCameraSetup >= Ms(p.CameraRefreshMs))
        {
            // The camera can drift (a stray key, a cutscene): set again only when it really did (read
            // from memory), not every half minute (the keys ended up in the message box: "ggggg").
            if (CameraMoved(state) || _cameraGaveUp != Never && now - _cameraGaveUp >= Ms(CameraAgainMs))
                ScheduleCamera(p, now);
            else
                _lastCameraSetup = now;
        }
        NoteCamera(state, now, actions);
        RunTimedKeys(now, actions, refresh);
        // Z every few seconds picks up anything around (also what the loot choices leave out), so
        // only when the bot doesn't walk to the items itself: then Z is pressed on the item.
        if (!p.PickUpDrops && p.LootEveryMs > 0 && now - _lastLootTap >= Ms(p.LootEveryMs * _lootJitter))
        {
            actions.Add(new KeyTapAction(p.Keys.Pickup));
            LastPickupWhy = "belirli aralıkla (eşyaya yürüme kapalı)";
            LastPickupScene = "";
            _lastLootTap = now;
            _lootJitter = 0.8 + 0.4 * _random.NextDouble(); // not like clockwork
        }
        if (now < _pauseUntil)
            return; // casting a skill: stand still a moment

        // Stepping aside around something we walked into.
        if (now < _sidestepUntil)
        {
            SetAttack(false, p, actions, refresh);
            SetMoves(_sidestepKeys, p, actions, refresh);
            return;
        }

        double cx = state.Width / 2.0, cy = state.Height / 2.0;
        Point? target = null;
        double best = double.MaxValue;
        // Mobs attacking us (or Metin stones, when preferred) come first.
        bool priority = state.PriorityMobs.Count > 0;
        // With the mobs from memory: the one worth most per second, and real distances.
        // Mobs outside the area aren't walked to at all (we'd only turn back halfway); those
        // attacking us are still fought.
        bool fromMemory = state.Targets.Count > 0;
        // Nor to mobs on a ledge or behind a spot we got stuck at before.
        _walkGoal = null;
        // A mob left as "can't get to it" that is next to us now was reachable after all (recorded:
        // the bot stood 6 s beside a sleeping mob of a group it had given up on).
        foreach (var (id, until) in _unreachable.ToList())
            if (now >= until || state.Targets.Any(t => t.Id == id && t.Distance <= t.Reach * ReachableAgain))
                _unreachable.Remove(id);
        if (fromMemory)
            state = state with { Targets = state.Targets.Where(t => InArea(t, p) && Walkable(t, state, now) &&
                                                                    (t.AttacksMe && !t.Ranged || t.Distance <= t.Reach || !_unreachable.ContainsKey(t.Id) && !AtNoGo(state, t))).ToList() };
        var chosen = state.Targets.Count > 0 ? ChooseTarget(state) : null;
        if (chosen != null)
        {
            target = chosen.Spot;
            best = Math.Sqrt(Math.Pow(chosen.Spot.X - cx, 2) + Math.Pow(chosen.Spot.Y - cy, 2));
            priority = chosen.Priority;
        }
        else if (!fromMemory)
        {
            foreach (var m in priority ? state.PriorityMobs : state.MobCandidates)
            {
                double d = Math.Sqrt(Math.Pow(m.X - cx, 2) + Math.Pow(m.Y - cy, 2));
                if (d < best) { best = d; target = m; }
            }
        }
        double radius = p.AttackRadius * state.Height;
        bool nextToUs = chosen != null ? chosen.Distance <= chosen.Reach : best <= radius;
        bool closeBy = chosen != null ? chosen.Distance <= chosen.Reach * 2 : best <= radius * 2;

        // A saved farm spot: walk there first (the area limit starts from there).
        if (TravelTick(state, p, actions, refresh))
            return;

        // A special item on the ground ("Topla"): straight to it, even with mobs hitting us — it is
        // worth more than the fight, and they follow anyway.
        if (state.Drops.FirstOrDefault(d => d.Special && !_ignoredDrops.ContainsKey(d.Id)) is { Id: not 0 } special &&
            GoForDrop(state, p, actions, refresh, radius, special))
        {
            if (!_specialNoted)
                actions.Add(new NoteAction("Özel eşya yerde: saldırı bırakılıp alınıyor."));
            _specialNoted = true;
            FarWait = "yanına gidiliyordu";
            FinishFight(p, actions, now);
            return;
        }
        _specialNoted = false;
        // A weapon / armour worth its price lying right by us: taken now, the fight going on after (the user, 2026-12-18:
        // at 04:59 a Büyük Balta and a Baltalı Mızrak 2 m away were gone 7 s later, the bot waiting for the mobs).
        if (state.Hp >= p.PotionHpBelow && state.Position is Vec3 feet &&
            state.Drops.FirstOrDefault(d => d.Valuable && !_ignoredDrops.ContainsKey(d.Id) && d.At is Vec3 at && feet.DistanceXY(at) <= ValuableInFight) is { Id: not 0 } valuable &&
            (state.Attackers.Count > 0 || state.Targets.Any(t => t.AttacksMe)) &&
            GoForDrop(state, p, actions, refresh, radius, valuable))
        {
            if (_valuableNoted != valuable.Id)
                actions.Add(new NoteAction($"💎 {valuable.Name} hemen yanımızda; dövüş arasında alınıyor."));
            _valuableNoted = valuable.Id;
            FinishFight(p, actions, now);
            return;
        }
        // An important item left behind (the fight, the area's edge, the bag emptied): back to it once nothing is after us.
        if (GoBackForDrop(state, p, actions, refresh, radius))
            return;

        // Stay in the area we started in (position from memory): walking back when too far.
        // Mobs hitting us close by are fought first: they would only follow and hit us on the way.
        bool hitClose = state.Targets.Any(m => m.AttacksMe && m.Distance <= HitCloseRange);
        if (LeashTick(state, p, actions, refresh, mobNextToUs: nextToUs || hitClose))
            return;

        // Loot lying close by first, when nothing is after us and no gathering is going on: walking
        // off to the next group left it behind (seen: yang 1 m away never picked up).
        if (!_pulling && !state.Targets.Any(t => t.AttacksMe) && GoForDrop(state, p, actions, refresh, radius))
        {
            FinishFight(p, actions, now);
            return;
        }

        // Gather the spawn groups around first, then fight them together.
        if (PullTick(state, p, actions, refresh, radius))
            return;

        if (state.Position != null && state.Camera != null) _waitingForNavigation = false;
        if (target is not Point t)
        {
            SetAttack(false, p, actions, refresh);
            FinishFight(p, actions, now);
            if (GoForDrop(state, p, actions, refresh, radius))
                return;
            // Names flicker for a moment while walking; only explore when they are really gone.
            if (now - _lastSeen < Ms(800))
            {
                SetMoves([], p, actions, refresh);
                return;
            }
            // Where the mobs were seen most (from memory): go there instead of zigzagging.
            if (WaitingSpot(state) is Vec3 spot && state.Position is Vec3 me && state.Camera is CameraView camera)
            {
                var (right, up) = camera.ToScreenDirection(spot.X - me.X, spot.Y - me.Y);
                double length = Math.Sqrt(right * right + up * up);
                if (length > 0 && CanApproachHotspot(spot, me, now, actions))
                {
                    if (!_toHotspot)
                        actions.Add(new NoteAction("Etrafta mob yok; mobların çok olduğu yere gidiliyor."));
                    _toHotspot = true;
                    SetMoves(Around(state, right / length * 100, -up / length * 100, 38, p, to: spot), p, actions, refresh);
                    CheckBlocked(state, p, actions);
                    if (Phase != BotPhase.Searching)
                        Enter(BotPhase.Searching, now);
                    return;
                }
            }
            _toHotspot = false;
            _trackedHotspot = null;
            // Knowing where we are: a calm wait for the mobs to come back, now and then a few steps to an open spot
            // inside the area (seen: zigzagging and turning round and round there, plainly a bot).
            if (state.Position is Vec3 here && state.Camera is CameraView view)
            {
                IdleInArea(state, p, actions, refresh, here, view);
                if (Phase != BotPhase.Searching)
                    Enter(BotPhase.Searching, now);
                return;
            }
            SetMoves([], p, actions, refresh);
            if (!_waitingForNavigation)
                actions.Add(new NoteAction("Mob araması için konum ve kamera bilgisi bekleniyor."));
            _waitingForNavigation = true;
            Did("Konum ve kamera bekleniyor");
            if (Phase != BotPhase.Searching)
                Enter(BotPhase.Searching, now);
            return;
        }

        _lastSeen = now;
        _trackedHotspot = null;
        _toHotspot = false;
        _waitingForNavigation = false;
        double dx = t.X - cx, dy = t.Y - cy;
        // Once attacking, keep at it a bit further out so it doesn't flip between walk and attack.
        // From memory: walk in to a little inside the reach, keep hitting up to 1.4 × the reach.
        bool inRange = chosen != null
            ? chosen.Distance <= chosen.Reach - 10 || (Phase == BotPhase.Fighting && chosen.Distance <= chosen.Reach * 1.4)
            : best <= radius || (Phase == BotPhase.Fighting && best <= radius * 1.4);
        if (inRange)
        {
            // Next to the character: attack. Walking while hitting halves the damage (measured: 96
            // HP/s walking vs 172 standing, the mob in reach), so the keys are let go while the mob
            // is within reach; steered onto it only when it is at the edge or no damage is done.
            SetMoves(SteerInReach(state, chosen, now) ? Towards(dx, dy, radius * 0.35, p) : [], p, actions, refresh);
            SetAttack(true, p, actions, refresh);
            PickUpUnderFeet(state, p, actions, radius);
            if (Phase != BotPhase.Fighting)
                Enter(BotPhase.Fighting, now);
            _wasFighting = true;
            _movingSince = Never;
            return;
        }

        // Not next to anything: first the loot lying close by, then the next mob.
        if (!priority)
        {
            SetAttack(false, p, actions, refresh);
            if (GoForDrop(state, p, actions, refresh, radius))
            {
                FinishFight(p, actions, now);
                return;
            }
        }

        // Head for the crowd if there is one worth it, else the nearest.
        _crowdTarget = null;
        if (!priority && p.PreferCrowds && !closeBy && PickCrowd(state, p, cx, cy) is Point crowd)
        {
            _crowdTarget = crowd;
            dx = crowd.X - cx;
            dy = crowd.Y - cy;
        }

        // Mobs running at us: stood still for, as a player does (walked towards each in turn it went to and fro).
        if (chosen != null && WaitForChasers(state, chosen, now))
        {
            SetAttack(false, p, actions, refresh);
            SetMoves([], p, actions, refresh);
            Did("Moblar geliyor; yerinde bekleniyor");
            if (Phase != BotPhase.Moving)
                Enter(BotPhase.Moving, now);
            _movingSince = Never;
            return;
        }

        // Not getting any closer to it (behind a wall, a rock, on a ledge): leave it for a while.
        if (chosen != null && !chosen.AttacksMe && NotGettingCloser(chosen, now))
        {
            _unreachable[chosen.Id] = now + Ms(UnreachableForMs);
            GaveUpAt(state, chosen.Position);
            StuckHere(state);
            actions.Add(new NoteAction($"{(chosen.Priority ? "Metin taşına" : "Moba")} {ApproachGiveUpMs / 1000} sn'dir yaklaşılamıyor; bir süre bırakıldı."));
            return;
        }

        // Walk towards it: W up, S down, A left, D right (both for diagonals).
        _walkGoal = chosen?.Position;
        SetAttack(false, p, actions, refresh);
        FinishFight(p, actions, now);
        // Around the other mobs on the way (the one gone for doesn't count).
        int goal = chosen?.Id ?? 0;
        SetMoves(Around(state, dx, dy, radius * 0.5, p, m => m.Id == goal, chosen?.Position), p, actions, refresh);
        Did("Moba yürüyor");
        if (Phase != BotPhase.Moving)
        {
            Enter(BotPhase.Moving, now);
            _movingSince = now;
        }
        if (CheckBlocked(state, p, actions, mobClose: closeBy))
            return;
        if (_movingSince != Never && now - _movingSince >= Ms(p.MoveStuckMs))
        {
            // The mob can't be reached: walk the other way for a moment and look elsewhere.
            StuckHere(state);
            if (chosen != null)
                GaveUpAt(state, chosen.Position);
            var away = Towards(-dx, -dy, radius * 0.5, p);
            actions.Add(new NoteAction("Moba ulaşılamıyor; başka yere bakılıyor."));
            StepAside(away, now, 1000);
            SetMoves(away, p, actions, refresh);
            _movingSince = Never;
            Enter(BotPhase.Searching, now);
        }
    }

    /// <summary>The farm spot was moved (another player took the old one): walk to the new one.</summary>
    internal void NewFarmSpot()
    {
        _atFarmSpot = _travelNoted = _travelLate = false;
        Traveling = false;
        _travelSince = Never;
        ResetLeash();
        ResetPull();
    }

    /// <summary>Mobs after us are waited for while one gets nearer (40 units) at least this often, for at most
    /// <see cref="WaitChasersMostMs"/>; then walked to for <see cref="NoWaitMs"/> at least.</summary>
    internal const int WaitChasersMs = 900, WaitChasersMostMs = 4000, NoWaitMs = 3000;
    private TimeSpan _waitSince = Never, _waitNearerAt = Never, _waitLast = Never, _noWaitUntil = Never;
    private double _waitNearest;

    private bool WaitForChasers(GameState state, TargetInfo chosen, TimeSpan now)
    {
        // A player attacking us, an archer: gone to.
        if (!chosen.AttacksMe || chosen.Ranged || chosen.Id < 0 || now < _noWaitUntil)
            return false;
        double nearest = state.Targets.Where(t => t.AttacksMe && !t.Ranged).Min(t => t.Distance);
        if (_waitSince == Never || now - _waitLast > Ms(500))
        {
            _waitSince = _waitNearerAt = now;
            _waitNearest = nearest;
        }
        _waitLast = now;
        if (nearest < _waitNearest - 40)
        {
            _waitNearest = nearest;
            _waitNearerAt = now;
        }
        if (now - _waitNearerAt < Ms(WaitChasersMs) && now - _waitSince < Ms(WaitChasersMostMs))
            return true;
        _waitSince = Never;
        _noWaitUntil = now + Ms(NoWaitMs);
        return false;
    }

    /// <summary>Walking to a mob to stick to at least this long (unless another can be hit right here).</summary>
    internal const int StickToTargetMs = 1500;
    private TimeSpan _targetSince = Never;

    /// <summary>Walking to a mob or stone without getting 1 m closer for this long: it can't be reached.</summary>
    internal const int ApproachGiveUpMs = 8000;
    /// <summary>One that couldn't be reached is left alone this long.</summary>
    internal const int UnreachableForMs = 120_000;
    private readonly Dictionary<int, TimeSpan> _unreachable = [];
    /// <summary>A mob left as unreachable this close (× its reach) is reachable again.</summary>
    internal const double ReachableAgain = 1.5;
    private int _approachId;
    private double _approachBest;
    private TimeSpan _approachSince = Never, _approachLast = Never;

    /// <summary>
    /// Measured on the real distance (not on the walk timers, which a step aside resets: seen walking
    /// 70 s around a rock towards a Metin stone): no metre closer to it in 8 s.
    /// </summary>
    private bool NotGettingCloser(TargetInfo target, TimeSpan now)
    {
        // Another one, or not walked to just now (fighting meanwhile): start measuring again.
        bool fresh = target.Id != _approachId || _approachSince == Never || now - _approachLast > Ms(1500);
        _approachLast = now;
        if (fresh || target.Distance < _approachBest - 100)
        {
            _approachId = target.Id;
            _approachBest = Math.Min(fresh ? double.MaxValue : _approachBest, target.Distance);
            _approachSince = now;
            return false;
        }
        if (now - _approachSince < Ms(ApproachGiveUpMs))
            return false;
        _approachId = 0;
        _approachSince = Never;
        return true;
    }

    private int _targetId;
    private bool _toHotspot;
    private Vec3? _trackedHotspot;
    private Vec3 _searchAnchor;
    private TimeSpan _searchMovedAt;
    private double _hotspotDistance;
    private TimeSpan _hotspotProgressAt, _hotspotRetryAt = Never;

    /// <summary>The place gone to is reached this near (world units); then waited there this long before another is gone to.</summary>
    internal const double SpotReached = 250;
    internal const int SpotRestMs = 8000, SpotRestMoreMs = 6000;
    private Vec3? _spotGoal;
    private TimeSpan _spotGoalLast = Never, _spotRestUntil = Never;

    /// <summary>
    /// Where the mobs are seen most, stuck to until we are there, then waited there for them. (The best place known is
    /// never the one we are near, so coming within 12 m of one made another the best: walked back and forth between two.)
    /// </summary>
    private Vec3? WaitingSpot(GameState state)
    {
        var now = state.Time;
        if (state.Position is not Vec3 me)
            return state.Hotspot;
        if (now < _spotRestUntil)
            return null;
        if (_spotGoal is null || now - _spotGoalLast > Ms(3000))
            _spotGoal = state.Hotspot;
        _spotGoalLast = now;
        if (_spotGoal is Vec3 goal && goal.DistanceXY(me) <= SpotReached)
        {
            _spotGoal = null;
            _spotRestUntil = now + Ms(SpotRestMs + _random.Next(SpotRestMoreMs));
        }
        return _spotGoal;
    }

    private bool CanApproachHotspot(Vec3 spot, Vec3 me, TimeSpan now, List<BotAction> actions)
    {
        if (now < _hotspotRetryAt) return false;
        double distance = me.DistanceXY(spot);
        if (_trackedHotspot == null || me.DistanceXY(_searchAnchor) >= 100)
        {
            _searchAnchor = me;
            _searchMovedAt = now;
        }
        if (_trackedHotspot is not Vec3 previous || previous.DistanceXY(spot) > 1
            || distance <= _hotspotDistance - 100)
        {
            _trackedHotspot = spot;
            _hotspotDistance = distance;
            _hotspotProgressAt = now;
        }
        if (now - _hotspotProgressAt < Ms(ApproachGiveUpMs) && now - _searchMovedAt < Ms(ApproachGiveUpMs)) return true;
        _hotspotRetryAt = now + Ms(15000);
        _spotGoal = null;
        _idleLast = Never;
        actions.Add(new NoteAction("Mob bölgesine yaklaşılamadı; alanda yeniden aranıyor."));
        return false;
    }

    /// <summary>Waiting for mobs: standing at least this long before the first few steps, and between two strolls (up to twice as long).</summary>
    internal const int IdleFirstMs = 6000, IdleStandMs = 10_000;
    private TimeSpan _idleLast = Never;
    private Vec3? _idleGoal;
    private TimeSpan _idleGoalUntil = Never, _idleNextMove = Never;

    /// <summary>No mob to go for: stand a while, then stroll to a random open spot inside the area, stand again.</summary>
    private void IdleInArea(GameState state, BotProfile p, List<BotAction> actions, bool refresh, Vec3 me, CameraView camera)
    {
        var now = state.Time;
        var center = _home ?? me;
        double reach = Math.Max(600, p.LeashMeters * 100) * 0.6;
        // Just nothing left to do (a fight over, the items taken): stood still first. An old stroll went on that very
        // moment, a few steps this way and that between two mobs.
        if (_idleLast == Never || now - _idleLast > Ms(1500))
        {
            _idleGoal = null;
            _idleNextMove = now + Ms(IdleFirstMs + _random.Next(IdleFirstMs));
        }
        _idleLast = now;
        if (_idleGoal is Vec3 goal && me.DistanceXY(goal) > 150 && now < _idleGoalUntil)
        {
            var (right, up) = camera.ToScreenDirection(goal.X - me.X, goal.Y - me.Y);
            double length = Math.Max(1e-6, Math.Sqrt(right * right + up * up));
            SetMoves(Around(state, right / length * 100, -up / length * 100, 38, p, to: goal), p, actions, refresh);
            if (CheckBlocked(state, p, actions))
                _idleGoal = null;
            Did("Mob bekleniyor; alanda yürünüyor");
            return;
        }
        if (_idleGoal != null)
        {
            _idleGoal = null;
            _idleNextMove = now + Ms(IdleStandMs + _random.Next(IdleStandMs)); // arrived: a while standing
        }
        SetMoves([], p, actions, refresh);
        Did("Mob bekleniyor");
        if (now < _idleNextMove)
            return;
        var map = TerrainHere(state);
        for (int i = 0; i < 10; i++)
        {
            double angle = _random.NextDouble() * Math.PI * 2, r = reach * (0.3 + 0.7 * _random.NextDouble());
            var to = new Vec3(center.X + Math.Cos(angle) * r, center.Y + Math.Sin(angle) * r, me.Z);
            if (map == null || map.LineClear(me, to))
            {
                _idleGoal = to;
                _idleGoalUntil = now + Ms(12000);
                return;
            }
        }
        _idleNextMove = now + Ms(4000);
    }

    private bool _atFarmSpot, _travelNoted;
    private TimeSpan _travelSince = Never;
    private double _travelLimitMs;
    private bool _travelLate;

    /// <summary>On the way to the saved farm spot (the engine doesn't open the M map meanwhile).</summary>
    internal bool Traveling { get; private set; }

    /// <summary>The walk to the saved farm spot isn't over yet: nothing else comes first.</summary>
    private bool TravelPending(GameState state, BotProfile p) =>
        p.NavigateMode && !_atFarmSpot && state.FarmSpot is Vec3 && state.Position is Vec3 && state.Follow == null;

    /// <summary>How long walking to the farm spot may take: 2 minutes, and a minute more for every 100 m.</summary>
    internal static double TravelLimitMs(double distance) => 120_000 + distance / 10000 * 60_000;

    /// <summary>
    /// Walks to the saved farm spot before farming starts (mobs met on the way follow and are
    /// fought there). Whatever happens — attacked, HP low, a long way — it goes on until within 5 m of it
    /// (the user: "ne olursa olsun kayıtlı farm alanına gidecek"); running away, breaks, emptying the bag
    /// and waiting for HP wait until then (see <see cref="TravelPending"/>). Potions are still drunk on the way.
    /// </summary>
    /// <returns>True while walking there.</returns>
    private bool TravelTick(GameState state, BotProfile p, List<BotAction> actions, bool refresh)
    {
        if (_atFarmSpot || state.FarmSpot is not Vec3 spot || state.Position is not Vec3 me || state.Camera is not CameraView camera)
            return false;
        var now = state.Time;
        double distance = me.DistanceXY(spot);
        if (_travelSince == Never)
        {
            _travelSince = now;
            _travelLimitMs = TravelLimitMs(distance);
        }
        if (distance <= 500)
        {
            _atFarmSpot = true;
            Traveling = false;
            if (_travelNoted)
                actions.Add(new NoteAction("Farm alanına varıldı; farm başlıyor."));
            return false;
        }
        if (!_travelLate && now - _travelSince > Ms(_travelLimitMs))
        {
            _travelLate = true;
            actions.Add(new NoteAction($"Farm alanına {_travelLimitMs / 60_000:0} dakikadır gidiliyor, {distance / 100:0} m kaldı; gitmeye devam ediliyor."));
        }
        Traveling = true;
        Did($"🚶 Kayıtlı farm alanına gidiliyor ({distance / 100:0} m)");
        if (!_travelNoted)
        {
            _travelNoted = true;
            actions.Add(new NoteAction($"Kayıtlı farm alanına gidiliyor ({distance / 100:0} m)."));
        }
        var (right, up) = camera.ToScreenDirection(spot.X - me.X, spot.Y - me.Y);
        double length = Math.Max(1e-6, Math.Sqrt(right * right + up * up));
        SetAttack(false, p, actions, refresh);
        SetMoves(Around(state, right / length * 100, -up / length * 100, 38, p, to: spot), p, actions, refresh);
        if (Phase != BotPhase.Moving)
            Enter(BotPhase.Moving, now);
        _movingSince = Never;
        CheckBlocked(state, p, actions);
        CheckTravelProgress(state, me, spot);
        return true;
    }
    /// <summary>Mobs attacking us this close (world units, 5 m) are fought before walking back into the area.</summary>
    internal const double HitCloseRange = 500;
    /// <summary>Mobs within this (world units, 8 m) are chosen before any further away.</summary>
    internal const double NearbyRange = 800;

    /// <summary>
    /// Picks the mob worth most per second: the experience it gives ÷ (time to walk there + time
    /// to kill it + 1 s). A damaged mob dies sooner, so it scores higher; the one being fought is
    /// finished first when it's hurt and close; another one has to be clearly better (×1.3) to
    /// switch to. With low HP, mobs that hit hard count less. Mobs attacking us (or preferred
    /// Metin stones) are chosen among themselves first.
    /// </summary>
    private TargetInfo ChooseTarget(GameState state)
    {
        var pool = state.Targets.Any(t => t.Priority) ? state.Targets.Where(t => t.Priority).ToList() : state.Targets.ToList();
        // Mobs close by come first: walking across the field for a slightly better one lost more
        // than it won (seen in the game: 15 s of walking past mobs). Far ones only when none is near.
        var nearby = pool.Where(t => t.Distance <= NearbyRange).ToList();
        if (nearby.Count > 0)
            pool = nearby;
        double dps = Math.Max(50, state.AttackPower); // roughly: the attack value per second
        double Score(TargetInfo t)
        {
            // Walking runs at ~350 units/s (measured), but with stops and mobs moving it's about 200.
            double walk = Math.Max(0, t.Distance - t.Reach) / 200;
            double kill = t.Hp / dps;
            double exp = t.Exp > 0 ? t.Exp : t.MaxHp * 0.3;
            double score = exp / (walk + kill + 1);
            if (state.Hp is < 0.4 && t.DamageMax > 0)
                score /= 1 + t.DamageMax / 100.0;
            return score;
        }
        var current = pool.FirstOrDefault(t => t.Id == _targetId);
        // Finish what we started — but a hurt mob knocked back out of reach (area skills push
        // mobs away; seen in the game) isn't walked after while another one can be hit right here:
        // it comes back by itself. Nor one a step out of reach behind the others: it was pushed towards through them.
        bool otherInReach = pool.Any(t => t.Id != _targetId && t.Distance <= t.Reach);
        if (current != null && current.Hp < current.MaxHp &&
            (current.Distance <= current.Reach || current.Distance <= current.Reach * 2.5 && !otherInReach))
            return current;
        if (current != null && current.Distance > current.Reach && otherInReach)
        {
            var near = pool.Where(t => t.Distance <= t.Reach).MaxBy(Score)!;
            _targetId = near.Id;
            return near;
        }
        // Mobs we can hit right here come first: one a little better behind them made the bot
        // walk around the others to it (they block the way), hitting nothing meanwhile.
        var inReach = pool.Where(t => t.Distance <= t.Reach).ToList();
        if (inReach.Count > 0)
        {
            pool = inReach;
            if (current != null && !inReach.Contains(current))
                current = null;
        }
        // Nothing to hit here: an archer attacking us is walked to first. The ones fighting up
        // close come to us by themselves; an archer stays 3 m off and shoots (recorded: two thirds of
        // the last mobs of a fight were archers the bot ended up walking after one by one).
        else if (pool.Where(t => t.Ranged && t.AttacksMe).ToList() is { Count: > 0 } archers)
        {
            pool = archers;
            if (current != null && !archers.Contains(current))
                current = null;
        }
        var best = pool.MaxBy(Score)!;
        if (current != null && (Score(best) < Score(current) * 1.3 || inReach.Count == 0 && state.Time - _targetSince < Ms(StickToTargetMs)))
            best = current;
        if (best.Id != _targetId)
            _targetSince = state.Time;
        _targetId = best.Id;
        return best;
    }

    private long _dropId;
    private TimeSpan _dropSince = Never, _lastDropTap = Never, _dropTriedAt = Never;
    private bool _specialNoted;
    /// <summary>How long an item has been gone for (only the ticks spent on it count).</summary>
    private TimeSpan _dropTrying;
    /// <summary>The item gone for now is given up after this long.</summary>
    private int _dropMostMs = DropGiveUpMs;
    private readonly Dictionary<long, TimeSpan> _ignoredDrops = [];

    /// <summary>Going for an item this long without getting it: left for DropRetryMs, then tried again.</summary>
    internal const int DropGiveUpMs = 8000, DropRetryMs = 20000, SpecialRetryMs = 5000;
    /// <summary>
    /// An item not reached twice is left for good (seen: an item inside a tree, the bot back at it every 20 s,
    /// stuck on the tree); where it lies is a place items aren't gone for (<see cref="BadDropSpotMs"/>, within
    /// <see cref="BadDropSpotRange"/>): another item falling into the same tree is left at once.
    /// </summary>
    internal const int DropTries = 2, BadDropSpotMs = 30 * 60_000;
    internal const double BadDropSpotRange = 150;
    /// <summary>A special item (an event's) is tried this often: too dear to leave after two goes (2026-12-20: a Fasulyeli
    /// Hamur 12–22 m off left for good, the way blocked by mobs and a wall).</summary>
    internal const int SpecialDropTries = 4;
    /// <summary>A special / valuable item further than this (world units) gets the longer time without progress: the way
    /// round a wall leads away from it at first.</summary>
    internal const double DropDetour = 500;
    private readonly Dictionary<long, int> _dropFails = [];
    /// <summary>Walking to an item without getting this much closer (world units) for <see cref="DropNoProgressMs"/>
    /// (side steps included): stuck on a tree or a rock — the item is left for good at once (the user: it kept walking
    /// at an item inside a tree; the side steps didn't count towards giving up).</summary>
    internal const double DropProgress = 40;
    internal const int DropNoProgressMs = 3000, SpecialNoProgressMs = 6000;
    /// <summary>This close to the item, standing still is picking it up, not being stuck.</summary>
    internal const double DropAtFeet = 100;
    /// <summary>Not gone for this long (a fight came between): the progress clock starts again.</summary>
    internal const int DropResumeMs = 4000;
    private double _dropBest = double.MaxValue;
    /// <summary>The pickup key pressed this often beside an item without getting it: stepped right onto it, pressing on.</summary>
    internal const int PressesBeforeStep = 2;
    /// <summary>After the first press the walk goes on this long (an item is taken ~0.25 s after the key).</summary>
    internal const int WalkOnMs = 400;
    /// <summary>An item that took this long beside it is told in the log (to find why).</summary>
    internal const int SlowPickMs = 3000;
    /// <summary>An ordinary item with junk close by: the key again only after this long. The first press has mostly taken it
    /// already and the game's list is a moment late: the second one took the junk (2026-12-20: "istenen 28 px; çöp: 84 px").</summary>
    internal const int PressAgainByJunkMs = 900;
    private int _dropPresses;
    private TimeSpan _dropBesideSince = Never;
    private string _dropName = "";

    /// <summary>"0,4 m; Z 7 kez; istenen 38 px; …": how it stood with the item gone for.</summary>
    private string DropScene(GameState state, GroundSpot drop) =>
        (state.Position is Vec3 me && drop.At is Vec3 at ? $"{me.DistanceXY(at) / 100:0.0} m; " : "") + $"Z {_dropPresses} kez; {PickScene(state, drop.Spot)}{WayScene(state, drop)}{(state.FreeSlots is int free ? $"; çantada {free} boş yer" : "")}";

    /// <summary>"; yol: köşeden, engel 0,9 m, uyuyan mob 1,2 m, duruyordu": what was in the way of an item not got to.</summary>
    private string WayScene(GameState state, GroundSpot drop)
    {
        if (state.Position is not Vec3 me || drop.At is not Vec3 at)
            return "";
        var parts = new List<string> { NextCorner(state, at) == null ? "düz" : "köşeden" };
        if (KnownObstacles(state).Select(o => o.DistanceXY(at)).DefaultIfEmpty(double.MaxValue).Min() is var tree && tree < 400)
            parts.Add($"eşyaya en yakın engel {tree / 100:0.0} m");
        if (state.Bodies.OrderBy(b => b.At.DistanceXY(at)).FirstOrDefault() is { Id: not 0 } body && body.At.DistanceXY(at) < 400)
            parts.Add($"{(body.Player ? "oyuncu" : body.Asleep ? "uyuyan mob" : "mob")} {body.At.DistanceXY(at) / 100:0.0} m");
        parts.Add(state.Walking == false ? "duruyordu" : "yürüyordu");
        return "; yol: " + string.Join(", ", parts);
    }

    /// <summary>The item gone for is gone from the ground: a slow one told.</summary>
    private void NoteSlowPick(GameState state, List<BotAction> actions)
    {
        if (_dropId == 0 || _dropBesideSince == Never || state.Drops.Any(d => d.Id == _dropId) || state.FarDrops.Any(d => d.Id == _dropId))
            return;
        var took = state.Time - _dropBesideSince;
        if (_dropPresses > 0 && took >= Ms(SlowPickMs) && state.Time - _dropTriedAt < Ms(1500))
            actions.Add(new NoteAction($"👁 {(_dropName.Length > 0 ? _dropName : "Eşya")} {took.TotalSeconds:0.0} sn'de alındı (Z {_dropPresses} kez; {LastPickupScene})."));
        _dropId = 0;
        _dropBesideSince = Never;
    }
    private TimeSpan _dropProgressAt = Never;
    private readonly List<(Vec3 At, TimeSpan Until)> _badDropSpots = [];

    /// <summary>The item couldn't be reached: left for a while, or for good the second time (its place noted).</summary>
    private void DropFailed(GroundSpot drop, TimeSpan now, List<BotAction> actions, bool stuck = false, string scene = "", bool inside = false)
    {
        int fails = _dropFails[drop.Id] = _dropFails.GetValueOrDefault(drop.Id) + 1;
        _dropId = 0;
        int tries = drop.Special || drop.Valuable ? SpecialDropTries : DropTries;
        string name = drop.Name.Length > 0 ? drop.Name : drop.Special ? "özel eşya" : "";
        string what = name.Length + scene.Length > 0 ? $" ({string.Join("; ", new[] { name, scene }.Where(x => x.Length > 0))})" : "";
        // A special or valuable item: the first time stuck it is tried again like any other (it is worth a second go).
        if (stuck && (fails < tries || !(drop.Special || drop.Valuable)))
        {
            if (drop.Special || drop.Valuable)
            {
                _ignoredDrops[drop.Id] = now + Ms(SpecialRetryMs);
                actions.Add(new NoteAction($"Yerdeki eşyaya{what} gidilirken takıldı; biraz sonra bir kez daha denenecek."));
                return;
            }
            _ignoredDrops[drop.Id] = now + Ms(BadDropSpotMs);
            if (drop.At is Vec3 spot)
                _badDropSpots.Add((spot, now + Ms(BadDropSpotMs)));
            actions.Add(new NoteAction($"Yerdeki eşyaya{what} gidilirken takıldı (ağaç, kaya içinde ya da arkasında); bırakıldı, o noktaya düşenler de alınmayacak."));
            return;
        }
        if (fails < tries)
        {
            // An important one is come back to soon: after 20 s it was gone or we had run on after the next group.
            _ignoredDrops[drop.Id] = now + Ms(drop.Special || drop.Valuable ? SpecialRetryMs : DropRetryMs);
            actions.Add(new NoteAction($"Yerdeki eşyaya{what} ulaşılamadı; biraz sonra bir kez daha denenecek."));
            return;
        }
        _ignoredDrops[drop.Id] = now + Ms(BadDropSpotMs);
        if (drop.At is Vec3 at)
            _badDropSpots.Add((at, now + Ms(BadDropSpotMs)));
        actions.Add(new NoteAction(inside ? $"Yerdeki eşyaya{what} ulaşılamıyor: çevresi dolaşıldı, kayanın ya da ağacın içinde kalmış; bırakıldı."
            : $"Yerdeki eşyaya{what} {(fails > 2 ? $"{fails}" : "iki")} kez ulaşılamadı (ağacın, kayanın içinde olabilir); bırakıldı, o noktaya düşenler de alınmayacak."));
    }

    /// <summary>A mob this near (world units, 2,5 m) while an item isn't got closer to: the mobs are in the way, not a tree.</summary>
    internal const double MobsInTheWay = 250;

    /// <summary>Items lying where one couldn't be reached before are left at once.</summary>
    private void LeaveBadDropSpots(GameState state)
    {
        var now = state.Time;
        _badDropSpots.RemoveAll(s => now >= s.Until);
        if (_badDropSpots.Count == 0)
            return;
        // A special or valuable one falling there later still gets its own tries.
        foreach (var d in state.Drops)
            if (!d.Special && !d.Valuable && d.At is Vec3 at && !_ignoredDrops.ContainsKey(d.Id) && _badDropSpots.Any(s => s.At.DistanceXY(at) <= BadDropSpotRange))
                _ignoredDrops[d.Id] = now + Ms(BadDropSpotMs);
        if (_dropFails.Count > 200)
            _dropFails.Clear();
    }
    /// <summary>An item the game said isn't ours is left this long (by then it is everyone's, or gone).</summary>
    internal const int NotOursMs = 180_000;
    /// <summary>Gathering only (attack off): someone else's item (the group's killer) is free for everyone
    /// after a while in the game; tried again this long after it fell, then every <see cref="NotOursRetryMs"/>,
    /// for at most <see cref="NotOursWaitMaxMs"/>.</summary>
    internal const int NotOursFreeMs = 32_000, NotOursRetryMs = 10_000, NotOursWaitMaxMs = 180_000;
    /// <summary>When each item on the ground was first seen (its age tells when it is free).</summary>
    private readonly Dictionary<long, TimeSpan> _dropSeenAt = [];
    private readonly HashSet<long> _waitTold = [];

    /// <summary>What each number on the ground was, and where.</summary>
    private readonly Dictionary<long, (Vec3 At, string Name)> _dropIs = [];
    /// <summary>The same item doesn't move further than this (world units).</summary>
    internal const double DropStays = 150;

    /// <summary>
    /// An item's number is its place in the game's memory, and the game gives it to a new item once the old one is gone:
    /// what was noted about the old one ("left for 30 minutes") is forgotten then. (2026-12-23 01:50: a Çorap fell 2 m
    /// away and wasn't even walked to, the bot took the yang beside it; two minutes later it was gone.)
    /// </summary>
    private void ForgetReusedDrops(GameState state)
    {
        foreach (var d in state.Drops.Concat(state.FarDrops))
        {
            if (d.At is not Vec3 at)
                continue;
            if (_dropIs.TryGetValue(d.Id, out var was) && (was.Name != d.Name || was.At.DistanceXY(at) > DropStays))
            {
                _ignoredDrops.Remove(d.Id);
                _dropFails.Remove(d.Id);
                _noRoomDrops.Remove(d.Id);
                _dropSeenAt.Remove(d.Id);
                _waitTold.Remove(d.Id);
                _farTold.Remove(d.Id);
                if (_dropId == d.Id)
                    _dropId = 0;
            }
            _dropIs[d.Id] = (at, d.Name);
        }
        if (_dropIs.Count > 1000)
            foreach (long id in _dropIs.Keys.Where(id => !_ignoredDrops.ContainsKey(id)).ToList())
                _dropIs.Remove(id);
    }

    private void NoteDropAges(GameState state)
    {
        foreach (var d in state.Drops)
            _dropSeenAt.TryAdd(d.Id, state.Time);
        if (_dropSeenAt.Count > 200)
            foreach (var id in _dropSeenAt.Keys.Where(id => !state.Drops.Any(d => d.Id == id)).ToList())
            {
                _dropSeenAt.Remove(id);
                _waitTold.Remove(id);
            }
    }

    /// <summary>The game's own chat lines since the last tick (set from the memory loop).</summary>
    private int _notOursHeard, _skillWaitsHeard, _noRoomHeard;
    /// <summary>Items the game said don't fit the bag, with the empty slots then: left until there are more.</summary>
    private readonly Dictionary<long, int> _noRoomDrops = [];
    internal const int NoRoomMs = 10 * 60_000;

    /// <summary>The game said (in the chat) an item isn't ours <paramref name="notOurs"/> times and
    /// "WAIT!" (a skill pressed too soon) <paramref name="skillWaits"/> times.</summary>
    public void GameSaid(int notOurs, int skillWaits, int noRoom = 0)
    {
        if (noRoom > 0)
            Interlocked.Add(ref _noRoomHeard, noRoom);
        if (notOurs > 0)
            Interlocked.Add(ref _notOursHeard, notOurs);
        if (skillWaits > 0)
            Interlocked.Add(ref _skillWaitsHeard, skillWaits);
    }

    private void HearGame(GameState state, List<BotAction> actions)
    {
        var now = state.Time;
        foreach (var (id, free) in _noRoomDrops.ToList())
            if (state.FreeSlots > free)
            {
                _noRoomDrops.Remove(id);
                _ignoredDrops.Remove(id);
            }
        if (Interlocked.Exchange(ref _noRoomHeard, 0) > 0 && now - _lastDropTap < Ms(4000))
        {
            // "Envanterde yeterli boşluk yok": the item tried doesn't fit (two slots, one under the other); tried again
            // once the bag has more room. The smaller ones go on being picked up.
            var tried = state.Drops.Where(d => !_ignoredDrops.ContainsKey(d.Id))
                .OrderBy(d => Math.Pow(d.Spot.X - state.Width / 2.0, 2) + Math.Pow(d.Spot.Y - state.Height / 2.0, 2)).FirstOrDefault();
            if (tried.Id != 0)
            {
                if (tried.Id == _dropId)
                    _dropId = 0;
                _ignoredDrops[tried.Id] = now + Ms(NoRoomMs);
                _noRoomDrops[tried.Id] = state.FreeSlots ?? 0;
                actions.Add(new NoteAction($"Eşya çantaya sığmıyor (oyun \"yer yok\" dedi; bizim sayımızla {state.FreeSlots?.ToString() ?? "?"} boş); çantada yer açılana kadar bırakıldı."));
            }
        }
        if (Interlocked.Exchange(ref _notOursHeard, 0) > 0 && now - _lastDropTap < Ms(4000))
        {
            // The pickup key takes the item closest to the character: that one is someone else's.
            double cx = state.Width / 2.0, cy = state.Height / 2.0;
            var theirs = state.Drops.Where(d => !_ignoredDrops.ContainsKey(d.Id))
                .OrderBy(d => Math.Pow(d.Spot.X - cx, 2) + Math.Pow(d.Spot.Y - cy, 2)).FirstOrDefault();
            if (theirs.Id != 0)
            {
                if (theirs.Id == _dropId)
                    _dropId = 0;
                var fell = _dropSeenAt.TryGetValue(theirs.Id, out var seen) ? seen : now;
                if (!_profile().Attack && now - fell < Ms(NotOursWaitMaxMs))
                {
                    // Gathering behind the group's killer: wait until it is free, then take it.
                    var free = fell + Ms(NotOursFreeMs);
                    _ignoredDrops[theirs.Id] = free > now + Ms(2000) ? free : now + Ms(NotOursRetryMs);
                    if (_waitTold.Add(theirs.Id))
                        actions.Add(new NoteAction($"Yerdeki eşya kesenin (oyun \"toplayamazsın\" dedi); herkese açılınca " +
                                                   $"(yaklaşık {Math.Max(2, (free - now).TotalSeconds):0} sn) alınacak."));
                }
                else
                {
                    _ignoredDrops[theirs.Id] = now + Ms(NotOursMs);
                    actions.Add(new NoteAction("Yerdeki eşya başkasının (oyun \"toplayamazsın\" dedi); bırakıldı."));
                }
            }
        }
        if (Interlocked.Exchange(ref _skillWaitsHeard, 0) > 0)
            SkillTooSoon(state, actions);
    }

    /// <summary>
    /// Walks to the nearest item on the ground and presses the pickup key on it. An item that
    /// can't be picked up within 5 s (someone else's, or the inventory is full) is left alone
    /// for a minute.
    /// </summary>
    /// <returns>True when this tick was spent on loot.</returns>
    /// <summary>Fighting with a wanted item lying right at our feet: keep hitting and press the
    /// pickup key now and then, so it is taken without stopping the fight.</summary>
    private readonly HashSet<int> _besideUs = [];
    private TimeSpan _besideDiedAt = Never;
    /// <summary>Looked at every tick: see <see cref="NearMobDying"/>.</summary>
    private bool _mobDying;
    /// <summary>A mob this near (world units) drops its items at our feet; with this little HP left it may die any moment; its
    /// items are in the game's list this long after it died at the latest.</summary>
    internal const double DropsAtFeet = 500, AboutToDie = 0.35;
    internal const int DropsShownMs = 1200;

    private bool NearMobDying(GameState state)
    {
        var all = state.Targets.Select(t => t.Id).ToHashSet();
        if (_besideUs.Any(id => !all.Contains(id)))
            _besideDiedAt = state.Time;
        var near = state.Targets.Where(t => t.Distance <= DropsAtFeet).ToList();
        _besideUs.Clear();
        _besideUs.UnionWith(near.Select(t => t.Id));
        return _besideDiedAt != Never && state.Time - _besideDiedAt < Ms(DropsShownMs) || near.Any(t => t.MaxHp > 0 && t.Hp < t.MaxHp * AboutToDie);
    }

    private void PickUpUnderFeet(GameState state, BotProfile p, List<BotAction> actions, double radius)
    {
        var now = state.Time;
        if (!p.PickUpDrops || now - _lastDropTap < Ms(700))
            return;
        double cx = state.Width / 2.0, cy = state.Height / 2.0;
        bool close = state.Drops.Any(d => !_ignoredDrops.ContainsKey(d.Id) && CleanPick(state, d) &&
                                          Math.Sqrt(Math.Pow(d.Spot.X - cx, 2) + Math.Pow(d.Spot.Y - cy, 2)) <= radius * 0.6);
        // Mobs dying around drop new items at our feet all the time: with any unwanted one this close the key isn't
        // pressed in the fight (2026-11-30: 73 of 134 unwanted items came in so); the wanted one is walked onto after.
        // Nor with a mob beside us about to die or just dead: its junk falls at our feet before the press gets to the game
        // (the user, 2026-12-17: "mobu öldürür öldürmez düşen çöp eşya direkt alınıyor").
        if (_mobDying || (CleanNow(state) is bool clean ? !clean || !close && !WantedAtFeet(state) : !close || JunkClose(state)))
            return;
        LastPickupScene = PickScene(state, null);
        actions.Add(new KeyTapAction(p.Keys.Pickup)
        {
            StillWanted = () =>
            {
                var live = LatestState?.Invoke();
                if (live != null)
                    LastPickupScene = PickScene(live, null);
                bool go = live is null || (CleanNow(live) ?? !JunkClose(live));
                if (go && live != null)
                    NotePick(live);
                return go;
            },
        });
        LastPickupWhy = "dövüşte ayak dibindeki eşya";
        _lastDropTap = now;
    }

    /// <summary>The item the key takes here isn't one given up on.</summary>
    private bool WantedAtFeet(GameState state) =>
        state.Picks is { } items && state.Position is Vec3 me && Takes(items, me, PickSure) is { Junk: false, Idle: false } first && !_ignoredDrops.ContainsKey(first.Id);

    /// <summary>A valuable item this near (world units, 3 m) is taken in a fight too.</summary>
    internal const double ValuableInFight = 300;
    private long _valuableNoted;

    /// <summary>An important item is gone back for up to this far outside the area (metres).</summary>
    internal const double FarOutsideArea = 25;
    /// <summary>Going back for a far item without getting closer this long (a way round takes a while): given up.</summary>
    internal const int FarNoProgressMs = 12000;
    private readonly HashSet<long> _farTold = [];
    /// <summary>Why the items left behind weren't gone for just now (told when one of them is lost).</summary>
    internal string FarWait = "";

    private bool NearArea(GroundSpot d, BotProfile p) =>
        p.LeashMeters <= 0 || _home is Vec3 home && d.At is Vec3 at && at.DistanceXY(home) <= (p.LeashMeters + FarOutsideArea) * 100;

    /// <summary>An important item left behind that will be gone back for once nothing is after us (none: Id 0).</summary>
    private GroundSpot ImportantFar(GameState state, BotProfile p) =>
        p.PickUpDrops && state.Follow == null ? state.FarDrops.FirstOrDefault(d => d.Special && !_ignoredDrops.ContainsKey(d.Id) && NearArea(d, p)) : default;

    private bool GoBackForDrop(GameState state, BotProfile p, List<BotAction> actions, bool refresh, double radius)
    {
        // The weapons and armour worth their price close by too: before the walk back into the area and the next gathering.
        List<GroundSpot> left = [.. state.FarDrops.Where(d => d.Special), .. state.Drops.Where(d => d.Valuable), .. state.FarDrops.Where(d => !d.Special)];
        if (left.Count == 0 || !p.PickUpDrops)
            return false;
        FarWait = state.Attackers.Count > 0 || state.Targets.Any(t => t.AttacksMe) ? "saldıran mob vardı"
            : _pulling ? "mob toplanıyordu" : WantsClean ? "çanta boşaltılıyordu" : state.Hp < p.PotionHpBelow ? "can azdı"
            : state.Follow != null ? "birinin peşindeydi" : "";
        if (FarWait.Length > 0)
            return false;
        var reachable = left.Where(d => !_ignoredDrops.ContainsKey(d.Id)).ToList();
        var far = reachable.FirstOrDefault(d => NearArea(d, p));
        if (far.Id == 0 || !GoForDrop(state, p, actions, refresh, radius, far))
        {
            FarWait = reachable.Count == 0 || far.Id != 0 ? "yanına ulaşılamadı" : "alan sınırının çok dışındaydı";
            return false;
        }
        if (!far.Far)
        {
            FinishFight(p, actions, state.Time);
            return true;
        }
        if (_farTold.Add(far.Id))
            actions.Add(new NoteAction($"⭐ {far.Name}: yerine geri dönülüyor" +
                (state.Position is Vec3 me && far.At is Vec3 there ? $" ({me.DistanceXY(there) / 100:0} m)." : ".")));
        FinishFight(p, actions, state.Time);
        CheckBlocked(state, p, actions);
        return true;
    }

    /// <summary>The nearest item of the best kind; the one gone for already is kept while it is as good (two about as near
    /// were gone for by turns).</summary>
    private GroundSpot NextDrop(GameState state)
    {
        var first = state.Drops.FirstOrDefault(d => !_ignoredDrops.ContainsKey(d.Id));
        if (first.Id == 0 || first.Id == _dropId)
            return first;
        if (state.Time - _dropTriedAt > Ms(1500))
            return StartOfTour(state, first);
        var now = state.Drops.FirstOrDefault(d => d.Id == _dropId && !_ignoredDrops.ContainsKey(d.Id));
        return now.Id != 0 && now.Special == first.Special && now.Valuable == first.Valuable ? now : StartOfTour(state, first);
    }

    /// <summary>Of the items as good as this one, the one the shortest round starts with.</summary>
    private GroundSpot StartOfTour(GameState state, GroundSpot first)
    {
        if (state.Position is not Vec3 me)
            return first;
        var same = state.Drops.Where(d => d.Special == first.Special && d.Valuable == first.Valuable && d.At != null && !_ignoredDrops.ContainsKey(d.Id))
            .OrderBy(d => d.At!.Value.DistanceXY(me)).Take(TourMost).ToList();
        if (same.Count < 2)
            return first;
        var next = state.Targets.Where(t => t.Position != null && t.Distance <= PullRange).MinBy(t => t.Distance)?.Position;
        return same[TourStart(me, [.. same.Select(d => d.At!.Value)], Heading(state, _profile()), next)];
    }

    /// <summary>A player standing this near an item (world units) may be in the way of it.</summary>
    internal const double PlayerByDrop = 130;
    /// <summary>Not getting nearer for this long with a player standing there: an ordinary item is left, a special one waited for.</summary>
    internal const int PlayerInWayMs = 1200;

    /// <summary>The mob being cut on the way to an important item (0: none), and how long that went on for this item.</summary>
    private int _cutMob;
    private TimeSpan _cutFor;
    /// <summary>Not getting nearer to an important item for this long with mobs round us: they are cut first; for one item
    /// this long at most.</summary>
    internal const int CutAfterMs = 900, CutMostMs = 20_000;

    /// <summary>
    /// The mobs' bodies close the way to an important item: the one in the way is killed, standing still, then on to the
    /// item. Before, the attack was let go of for the item and the bot pushed against them until it gave up (2026-12-23:
    /// Fasulyeli Hamur 2,2 m away with 12 mobs round us, never pressed for, gone a moment later).
    /// </summary>
    private bool CutWayTo(GameState state, BotProfile p, List<BotAction> actions, bool refresh, double radius, GroundSpot drop, Vec3 me, Vec3 there)
    {
        var now = state.Time;
        var inReach = state.Targets.Where(t => t.Position != null && t.Distance <= t.Reach).ToList();
        var mob = inReach.FirstOrDefault(t => t.Id == _cutMob);
        double away = me.DistanceXY(there);
        bool may = (drop.Special || drop.Valuable) && !drop.Far && away > PickSure && _cutFor < Ms(CutMostMs);
        if (mob == null && may && now - _dropProgressAt > Ms(CutAfterMs))
        {
            // On the side of the item, the nearest to the straight way there.
            double ux = (there.X - me.X) / away, uy = (there.Y - me.Y) / away;
            mob = inReach.Select(t => (Mob: t, X: t.Position!.Value.X - me.X, Y: t.Position!.Value.Y - me.Y))
                .Where(t => t.X * ux + t.Y * uy > 0 && t.X * ux + t.Y * uy < away + 100)
                .OrderBy(t => Math.Abs(t.X * uy - t.Y * ux)).Select(t => t.Mob).FirstOrDefault();
        }
        if (mob == null || !may)
        {
            if (_cutMob != 0)
            {
                // The way is free: the clocks for getting there start again.
                _cutMob = 0;
                _dropBest = double.MaxValue;
                _dropProgressAt = now;
            }
            return false;
        }
        _cutMob = mob.Id;
        double dx = mob.Spot.X - state.Width / 2.0, dy = mob.Spot.Y - state.Height / 2.0;
        SetMoves(SteerInReach(state, mob, now) ? Towards(dx, dy, radius * 0.35, p) : [], p, actions, refresh);
        SetAttack(true, p, actions, refresh);
        Did("Eşyanın önünü kapatan mob kesiliyor");
        return true;
    }

    private bool GoForDrop(GameState state, BotProfile p, List<BotAction> actions, bool refresh, double radius, GroundSpot? only = null)
    {
        var now = state.Time;
        foreach (var (id, until) in _ignoredDrops.ToList())
            if (now >= until)
                _ignoredDrops.Remove(id);
        var drop = only ?? NextDrop(state);
        if (!p.PickUpDrops || drop.Id == 0)
            return false;
        // Only the time actually spent going for it counts (a fight in between doesn't use it up);
        // a special item gets longer (it may be far, mobs may be in the way).
        if (drop.Id != _dropId)
        {
            // Behind a wall or a rock with no way round (the map's obstacles): not walked to at all.
            if (!DropReachable(state, drop))
            {
                _ignoredDrops[drop.Id] = now + Ms(drop.Far ? DropRetryMs * 3 : DropRetryMs);
                actions.Add(new NoteAction("Yerdeki eşyaya yol yok (duvar ya da kaya arkasında); bırakıldı."));
                return false;
            }
            _dropId = drop.Id;
            _dropSince = now;
            _dropPresses = 0;
            _dropBesideSince = Never;
            _dropName = drop.Name;
            _dropTrying = TimeSpan.Zero;
            _dropBest = double.MaxValue;
            _dropProgressAt = now;
            _cutMob = 0;
            _cutFor = TimeSpan.Zero;
            // A far one gets the time to walk there too (2 m a second, ways round included).
            _dropMostMs = !drop.Special && !drop.Valuable ? DropGiveUpMs : 20000 + (drop.Far && state.Position is Vec3 from && drop.At is Vec3 goal ? (int)(from.DistanceXY(goal) * 5) : 0);
        }
        else if (now - _dropTriedAt < Ms(1000))
        {
            // Cutting the way free to it isn't time spent failing to get there.
            if (_cutMob != 0)
                _cutFor += now - _dropTriedAt;
            else
                _dropTrying += now - _dropTriedAt;
        }
        else if (now - _dropTriedAt > Ms(DropResumeMs))
        {
            // Back to it after a fight: the progress clock starts again, and so does how near we are (it had been 1 m away
            // before the fight: coming back from 15 m never counted as getting closer, given up in 6 s).
            _dropProgressAt = now;
            _dropBest = double.MaxValue;
        }
        else
        {
            // A skill, a hit or a step aside in between: that time isn't time spent not getting nearer (2026-12-24: yang 5 m off on
            // a free way given up the moment it was gone for again, and where it lay left for half an hour).
            _dropProgressAt += now - _dropTriedAt;
        }
        _dropTriedAt = now;
        // Getting closer? Counted in real time, side steps around a tree included.
        if (state.Position is Vec3 me && drop.At is Vec3 there)
        {
            double away = me.DistanceXY(there);
            NoteNearer(now, drop.Id, away);
            PressAtLastReach(state, p, actions, drop, me, there);
            if (CutWayTo(state, p, actions, refresh, radius, drop, me, there))
                return true;
            if (away < _dropBest - DropProgress || away <= DropAtFeet || _round is { } going && going.Id == drop.Id && now - going.Seen <= Ms(300))
            {
                _dropBest = Math.Min(_dropBest, away);
                _dropProgressAt = now;
            }
            else if (now - _dropProgressAt > Ms(PlayerInWayMs) && away <= 350 && state.Bodies.Any(b => b.Player && b.At.DistanceXY(there) <= PlayerByDrop)
                     && now - _dropProgressAt <= Ms(SpecialNoProgressMs))
            {
                // Someone stands on or right by it: not walked against (the user: "inatla oyuncunun üzerine doğru yürüdü").
                SetAttack(false, p, actions, refresh);
                SetMoves([], p, actions, refresh);
                if (!drop.Special && !drop.Valuable)
                {
                    _ignoredDrops[drop.Id] = now + Ms(DropRetryMs);
                    _dropId = 0;
                    actions.Add(new NoteAction($"{(drop.Name.Length > 0 ? drop.Name : "Eşya")}: yanında oyuncu duruyor, yol kapalı; zorlanmadı, biraz sonra bakılacak."));
                    return false;
                }
                Did("Eşyanın yanındaki oyuncunun çekilmesi bekleniyor");
                return true;
            }
            else if (now - _dropProgressAt > Ms(drop.Far || (drop.Special || drop.Valuable) && away > DropDetour ? FarNoProgressMs : drop.Special || drop.Valuable ? SpecialNoProgressMs : DropNoProgressMs))
            {
                // Mobs round us hold us up too (2026-12-18: most "takıldı" came right after a fight): then it isn't
                // the place's fault — tried again in a while, the place not given up.
                DropFailed(drop, now, actions, stuck: !state.Targets.Any(t => t.Distance <= MobsInTheWay), scene: DropScene(state, drop));
                SetMoves([], p, actions, refresh);
                return false;
            }
        }
        int? round = RoundTheRock(state, drop);
        if (_insideRock.Remove(drop.Id))
        {
            _round = null;
            _dropFails[drop.Id] = SpecialDropTries;
            DropFailed(drop, now, actions, scene: DropScene(state, drop), inside: true);
            SetMoves([], p, actions, refresh);
            return false;
        }
        // Someone else's item is told by the game ("toplayamazsın", see HearGame). One that still
        // isn't taken after a while (something in the way): left for a little, then tried again.
        if (_dropTrying > Ms(_dropMostMs) + (_round?.Id == drop.Id ? _round.Spent : TimeSpan.Zero))
        {
            DropFailed(drop, now, actions, scene: DropScene(state, drop));
            return false;
        }
        // Nothing to hit here: let go of the attack key, straight to the item.
        SetAttack(false, p, actions, refresh);
        double dx = drop.Spot.X - state.Width / 2.0, dy = drop.Spot.Y - state.Height / 2.0;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        // An unwanted item lying closer would be taken instead: step right onto the wanted one first
        // (standing on it, it is pressed anyway).
        // Only an unwanted item lying closer than this one matters here (the key takes the closest). Any junk within
        // JunkClearMetres made it step right onto the item too, and with the 8 walking directions it circled round
        // it (2026-11-30): that rule stays for the presses in a fight only.
        bool junkCloser = !drop.Far && JunkCloser(state, drop.Spot);
        // Standing on it (from memory): it is the closest now, whatever the screen shows — pressed, no circling.
        if (junkCloser && state.Position is Vec3 feet && drop.At is Vec3 lies && feet.DistanceXY(lies) <= DropOnTop)
            junkCloser = false;
        // The game's own list known: what the key takes is known too, and where to stand for it.
        bool onTop = JunkOnTop(state, drop.Spot);
        Vec3? pickFrom = null;
        bool listed = false, reached = false;
        if (state.Picks is { } picks && state.Position is Vec3 here && picks.FirstOrDefault(i => i.Id == drop.Id) is { Id: not 0 } wantedPick)
        {
            listed = true;
            junkCloser = onTop = false;
            reached = wantedPick.At.DistanceXY(here) <= PickSure;
            if (wantedPick.At.DistanceXY(here) <= PickPlan && !PickIsClean(picks, here))
            {
                pickFrom = PickSpot(picks, here, wantedPick);
                onTop = pickFrom == null;
                // Junk in reach: stepped to where it isn't. Nothing in reach yet: that spot is walked to as usual.
                junkCloser = pickFrom != null && Takes(picks, here, PickMost) is { Junk: true };
            }
        }
        if (_junkStepDrop != drop.Id)
        {
            _junkStepDrop = drop.Id;
            _junkStepSince = Never;
        }
        // Counted from the first step and not started again when the junk comes and goes on the way (it was, and
        // the circling went on).
        if (junkCloser && _junkStepSince == Never)
            _junkStepSince = now;
        // Couldn't get closer to it than the unwanted one, or junk lies right on it: a special item is taken with
        // the junk (thrown away later), so is a weapon worth its price (the user, 2026-12-18); an ordinary one is left — not worth filling the bag with junk (the user:
        // daggers, fans and bows came in this way, and the bag was emptied every 7 minutes).
        bool withJunk = false;
        if (junkCloser && now - _junkStepSince > Ms(JunkStepMaxMs) || !junkCloser && onTop)
        {
            if (!drop.Special && !drop.Valuable)
            {
                // Left a while; the second time for good (before, it came back to it every 20 s).
                int fails = _dropFails[drop.Id] = _dropFails.GetValueOrDefault(drop.Id) + 1;
                _ignoredDrops[drop.Id] = now + Ms(fails < DropTries ? DropRetryMs : BadDropSpotMs);
                _junkStepSince = Never;
                SetMoves([], p, actions, refresh);
                return false;
            }
            junkCloser = false;
            withJunk = true;
        }
        if (listed && !reached && !junkCloser && (round ?? PushOn(state, drop)) is int straight)
        {
            SetMoves(KeysOf(straight, p), p, actions, refresh);
        }
        else if (pickFrom is Vec3 stand && !withJunk && state.Camera is CameraView view && state.Position is Vec3 us)
        {
            // To the spot where the key takes this one and not the junk beside it.
            var (right, up) = view.ToScreenDirection(stand.X - us.X, stand.Y - us.Y);
            SetMoves(Around(state, right, -up, 12, p, to: stand), p, actions, refresh);
        }
        else if (junkCloser && distance > radius * 0.08)
        {
            SetMoves(Towards(dx, dy, radius * 0.04, p), p, actions, refresh);
        }
        else if (distance <= radius * 0.5 || reached)
        {
            if (_dropBesideSince == Never)
                _dropBesideSince = now;
            // Pressed a few times and still there: not stood beside it, stepped right onto it while pressing on.
            // The first press goes out walking on, onto the item (the user, 2026-12-24: it stopped and went on again at every
            // item, 13–21 times a minute; in the trial 10 → 3, turning back 3.8 → 2.7). Not taken that way: stood for as before. Nor with
            // junk by the item: where the key takes the right one isn't left.
            bool walkOn = !onTop && !withJunk && (!listed || drop.At is Vec3 item && PickIsClean(state.Picks!, item)) && (_dropPresses == 0 || _dropPresses == 1 && now - _lastDropTap < Ms(WalkOnMs));
            PickWalking = walkOn;
            SetMoves(_dropPresses >= PressesBeforeStep && distance > radius * 0.1 ? Towards(dx, dy, radius * 0.04, p)
                : walkOn ? Around(state, dx, dy, radius * 0.25, p, to: drop.At) : [], p, actions, refresh);
            // An ordinary item: a moment for the junk of a mob just dead beside us to show first (stepped round then).
            if (now - _lastDropTap >= Ms(!drop.Special && (listed ? CleanNow(state) != true : JunkClose(state)) ? PressAgainByJunkMs : 400) && (drop.Special || _besideDiedAt == Never || now - _besideDiedAt >= Ms(DropsShownMs)))
            {
                // Looked at again as the key goes out: junk fallen closer meanwhile isn't taken for an ordinary item.
                if (LatestState == null)
                    LastPickupScene = PickScene(state, drop.Spot);
                actions.Add(new KeyTapAction(p.Keys.Pickup)
                {
                    StillWanted = () =>
                    {
                        var live = LatestState?.Invoke();
                        bool go = drop.Special || withJunk || live is null || live.Picks?.Any(i => i.Id == drop.Id) == true && CleanNow(live) == true || live.Picks == null && live.Drops.FirstOrDefault(d => d.Id == drop.Id) is { Id: not 0 } lying &&
                            (CleanPick(live, lying) || live.Position is Vec3 at && lying.At is Vec3 spot && at.DistanceXY(spot) <= DropOnTop && !JunkOnTop(live, lying.Spot));
                        // What was around as the key really went out (a press held back left its own scene here before,
                        // 2026-12-20: "istenen 44 px; çöp: 18 px"): told if junk comes in.
                        if (go && live != null)
                            LastPickupScene = live.Drops.FirstOrDefault(d => d.Id == drop.Id) is { Id: not 0 } there
                                ? PickScene(live, there.Spot) : "istenen artık yerde değildi; " + PickScene(live, null);
                        if (go)
                        {
                            PickPressed?.Invoke(drop.Id);
                            if (live != null)
                                NotePick(live);
                        }
                        return go;
                    },
                });
                LastPickupWhy = drop.Special || withJunk ? "özel eşyaya yürüyüp (yanında çöp olabilir)" : "eşyaya yürüyüp";
                _lastDropTap = now;
                _dropPresses++;
            }
        }
        else
        {
            SetMoves(Around(state, dx, dy, radius * 0.25, p, to: drop.At), p, actions, refresh);
        }
        if (Phase != BotPhase.Looting)
            Enter(BotPhase.Looting, now);
        _movingSince = Never;
        Did(drop.Special ? "🎁 Özel eşyaya gidiliyor" : "Yerdeki eşya alınıyor");
        return true;
    }

    /// <summary>
    /// The best group of mobs to walk into: for every mob, the mobs within CrowdRadius of it
    /// form a group; groups with at least CrowdMinMobs score count ÷ (1 + distance / ¼ screen),
    /// so a big group close by wins and a far one has to be much bigger. The group chosen last
    /// time is kept unless another scores clearly better (×1.3), so the bot doesn't zigzag.
    /// </summary>
    /// <returns>The group's centre, or null when no group is big enough.</returns>
    private Point? PickCrowd(GameState state, BotProfile p, double cx, double cy)
    {
        var mobs = state.MobCandidates;
        double reach = p.CrowdRadius * state.Height, scale = state.Height * 0.25;
        Point? bestCentre = null, keptCentre = null;
        double bestScore = 0, keptScore = 0;
        foreach (var m in mobs)
        {
            var group = mobs.Where(o => Math.Sqrt(Math.Pow(o.X - m.X, 2) + Math.Pow(o.Y - m.Y, 2)) <= reach).ToList();
            if (group.Count < p.CrowdMinMobs)
                continue;
            var centre = new Point((int)group.Average(o => o.X), (int)group.Average(o => o.Y));
            double distance = Math.Sqrt(Math.Pow(centre.X - cx, 2) + Math.Pow(centre.Y - cy, 2));
            double score = group.Count / (1 + distance / scale);
            if (score > bestScore) { bestScore = score; bestCentre = centre; }
            if (_lastCrowd is Point last && Math.Abs(centre.X - last.X) + Math.Abs(centre.Y - last.Y) < reach && score > keptScore)
            {
                keptScore = score;
                keptCentre = centre;
            }
        }
        var chosen = keptCentre is not null && keptScore * 1.3 >= bestScore ? keptCentre : bestCentre;
        _lastCrowd = chosen;
        return chosen;
    }

    /// <summary>A sleeping mob is passed this far off (world units, from its middle) where there is room, a player a little less.</summary>
    internal const double MobRoom = 220, PlayerRoom = 170;
    /// <summary>Our own body with a little to spare (world units): added to the other's radius it is where the two touch.</summary>
    internal const double OwnBody = 50;
    /// <summary>Walking without getting on for this long with somebody right there: another way is taken at once.</summary>
    internal const int PushMostMs = 350;
    /// <summary>The way that got us nowhere isn't taken again for this long.</summary>
    internal const int BlockedWayMs = 1500;
    /// <summary>This near (world units) there is nowhere left to walk to (nearer still for a spot to pick an item up from:
    /// a hand's breadth short of it the key takes nothing).</summary>
    internal const double ThereAlready = 25;
    private TimeSpan _pushSince = Never, _blockedWayUntil = Never;
    private int _blockedWay = -1;

    /// <summary>
    /// The keys to walk to a point round everybody in the way (mobs, players, trees run into before): see
    /// <see cref="Steering"/>. Without the positions from memory simply towards it.
    /// </summary>
    private HashSet<Keys> Around(GameState state, double dx, double dy, double dead, BotProfile p, Func<TargetInfo, bool>? goingFor = null, Vec3? to = null)
    {
        // A wall, a house or a rock between us and where we go (the map's obstacles): head for the way round.
        Vec3? corner = to is Vec3 end ? NextCorner(state, end) ?? end : null;
        if (corner is not Vec3 goal || state.Camera is not CameraView camera || state.Position is not Vec3 me)
            return Steady(dx, dy, dead, p);
        if (goal.DistanceXY(me) < Math.Min(ThereAlready, dead / 4))
            return [];
        var bodies = InTheWay(state, me, camera, goingFor, to);
        int held = HeldWay(p);
        NotePush(state, bodies, held);
        var (right, up) = camera.ToScreenDirection(goal.X - me.X, goal.Y - me.Y);
        var map = TerrainHere(state);
        double yaw = camera.Yaw * Math.PI / 180, fx = Math.Cos(yaw), fy = Math.Sin(yaw);
        int way = Steering.Pick(right, -up, bodies, held, state.Time < _blockedWayUntil ? _blockedWay : -1,
            map == null ? null : (x, y) => map.LineClear(me, new Vec3(me.X - x * fy - y * fx, me.Y + x * fx - y * fy, me.Z)));
        return KeysOf(way, p);
    }

    /// <summary>Everybody near who isn't what we walk to, seen from the character.</summary>
    private List<SteerBody> InTheWay(GameState state, Vec3 me, CameraView camera, Func<TargetInfo, bool>? goingFor, Vec3? to)
    {
        var ours = goingFor == null ? [] : state.Targets.Where(goingFor).Select(t => t.Id).ToHashSet();
        var list = new List<SteerBody>();
        foreach (var b in state.Bodies)
        {
            double away = b.At.DistanceXY(me);
            // Those after us come along anyway: only the ones right here are in the way. The one we go to (an
            // attacking player has another number there) isn't.
            if (ours.Contains(b.Id) || away > Steering.Look || !b.Asleep && !b.Player && b.Radius < 100 && away > 300 ||
                goingFor != null && to is Vec3 goal && b.At.DistanceXY(goal) < 5)
                continue;
            var (right, up) = camera.ToScreenDirection(b.At.X - me.X, b.At.Y - me.Y);
            double touch = b.Radius + OwnBody;
            list.Add(new SteerBody(right, -up, touch, b.Asleep ? Math.Max(MobRoom, touch + 60) : b.Player ? PlayerRoom : touch + 20, b.Asleep ? 130 : b.Player ? 90 : 20));
        }
        foreach (var o in KnownObstacles(state))
        {
            var (right, up) = camera.ToScreenDirection(o.X - me.X, o.Y - me.Y);
            list.Add(new SteerBody(right, -up, 80, ObstacleClearance, 60));
        }
        return list;
    }

    /// <summary>Walking into somebody without getting on: that way is given up for a moment (it was pushed against for seconds).</summary>
    private void NotePush(GameState state, List<SteerBody> bodies, int held)
    {
        var now = state.Time;
        bool pushing = held >= 0 && state.Walking == false && now - _attackReleasedAt >= Ms(700);
        if (pushing)
        {
            var (ux, uy) = Steering.Unit(held);
            pushing = bodies.Any(b => Math.Sqrt(b.X * b.X + b.Y * b.Y) is var away && away <= b.Hard + 50 && b.X * ux + b.Y * uy > away * 0.3);
        }
        if (!pushing)
            _pushSince = Never;
        else if (_pushSince == Never)
            _pushSince = now;
        else if (now - _pushSince >= Ms(PushMostMs))
        {
            _blockedWay = held;
            _blockedWayUntil = now + Ms(BlockedWayMs);
            _pushSince = Never;
        }
    }

    /// <summary>The direction walked now (as in <see cref="Steering.Unit"/>), -1 when standing.</summary>
    private int HeldWay(BotProfile p)
    {
        int x = (_heldMoves.Contains(p.Keys.MoveRight) ? 1 : 0) - (_heldMoves.Contains(p.Keys.MoveLeft) ? 1 : 0);
        int y = (_heldMoves.Contains(p.Keys.MoveBack) ? 1 : 0) - (_heldMoves.Contains(p.Keys.MoveForward) ? 1 : 0);
        return x == 0 && y == 0 ? -1 : ((int)Math.Round(Math.Atan2(y, x) / (Math.PI / 4)) + 8) % 8;
    }

    private static HashSet<Keys> KeysOf(int way, BotProfile p)
    {
        var (x, y) = Steering.Unit(way);
        return Towards(x, y, 0.3, p);
    }

    /// <summary>
    /// Like <see cref="Towards"/>, but a direction key already held is kept until the way is clearly
    /// inside the dead zone (recorded: keys pressed and let go several times a second at the edge).
    /// </summary>
    private HashSet<Keys> Steady(double dx, double dy, double dead, BotProfile p)
    {
        var keys = Towards(dx, dy, dead, p);
        double keep = dead * 0.4;
        void Hold(Keys key, bool stillThatWay) { if (_heldMoves.Contains(key) && stillThatWay) keys.Add(key); }
        Hold(p.Keys.MoveRight, dx > keep);
        Hold(p.Keys.MoveLeft, dx < -keep);
        Hold(p.Keys.MoveBack, dy > keep);
        Hold(p.Keys.MoveForward, dy < -keep);
        return keys;
    }

    private static HashSet<Keys> Towards(double dx, double dy, double dead, BotProfile p)
    {
        var keys = new HashSet<Keys>();
        if (dx > dead) keys.Add(p.Keys.MoveRight);
        if (dx < -dead) keys.Add(p.Keys.MoveLeft);
        if (dy > dead) keys.Add(p.Keys.MoveBack);
        if (dy < -dead) keys.Add(p.Keys.MoveForward);
        return keys;
    }

    /// <summary>The fight just ended (no mob next to us any more): grab the loot, count it.</summary>
    private int _reachTarget, _reachHp;
    private TimeSpan _reachHpAt = Never, _steerUntil = Never;
    /// <summary>No damage for this long with the mob in reach: step onto it a moment (maybe facing away).</summary>
    internal const int NoDamageSteerMs = 1500;

    /// <summary>
    /// Whether to keep walking onto the mob being hit: not while it is in reach (from memory) and
    /// its HP goes down; yes at the edge of the reach, without memory, or after 1.5 s without damage.
    /// </summary>
    private bool SteerInReach(GameState state, TargetInfo? mob, TimeSpan now)
    {
        if (mob == null || mob.Distance > mob.Reach)
            return true;
        if (mob.Id != _reachTarget || mob.Hp < _reachHp)
        {
            _reachTarget = mob.Id;
            _reachHp = mob.Hp;
            _reachHpAt = now;
            return now < _steerUntil;
        }
        if (now - _reachHpAt > Ms(NoDamageSteerMs))
        {
            _steerUntil = now + Ms(400);
            _reachHpAt = now;
        }
        return now < _steerUntil;
    }

    /// <summary>
    /// Whether an unwanted item lies closer to the character than this wanted one (screen pixels
    /// from the middle; the camera looks down): the pickup key would take that one.
    /// </summary>
    internal static bool JunkCloser(GameState state, Point wanted)
    {
        if (state.Junk.Count == 0)
            return false;
        double cx = state.Width / 2.0, cy = state.Height / 2.0;
        double mine = Math.Sqrt(Math.Pow(wanted.X - cx, 2) + Math.Pow(wanted.Y - cy, 2));
        // One lying on top of the wanted item can't be stepped past (the bot circled there, seen in
        // the game): both are taken, the unwanted one is thrown away later.
        double onTop = JunkOnTopPx * state.Height / 1080.0;
        return state.Junk.Any(j => Math.Sqrt(Math.Pow(j.X - wanted.X, 2) + Math.Pow(j.Y - wanted.Y, 2)) > onTop &&
                                   Math.Sqrt(Math.Pow(j.X - cx, 2) + Math.Pow(j.Y - cy, 2)) <= mine + 4);
    }

    /// <summary>An unwanted item lies right on the wanted one: the pickup key would take it too.</summary>
    internal static bool JunkOnTop(GameState state, Point wanted)
    {
        double onTop = JunkOnTopPx * state.Height / 1080.0;
        return state.Junk.Any(j => Math.Sqrt(Math.Pow(j.X - wanted.X, 2) + Math.Pow(j.Y - wanted.Y, 2)) <= onTop);
    }

    /// <summary>
    /// The pickup key may be pressed for this item: nothing unwanted closer, and — for an ordinary item (yang,
    /// potions, a weapon picked to look at its bonuses) — nothing unwanted lying on it either. A special one
    /// ("Topla", rewards, valuable materials) is worth taking some junk along (thrown away later).
    /// </summary>
    internal static bool CleanPick(GameState state, GroundSpot drop) =>
        !JunkCloser(state, drop.Spot) && (drop.Special || !JunkOnTop(state, drop.Spot));

    /// <summary>An unwanted item this close to the wanted one (screen pixels at 1080 high) lies on top of it.</summary>
    internal const double JunkOnTopPx = 20;
    /// <summary>Stepping onto a wanted item this long with junk still closer: the key is pressed anyway.</summary>
    internal const int JunkStepMaxMs = 2500;
    /// <summary>The character this close to a wanted item (world units, 100 = 1 m, from memory) stands on it.</summary>
    internal const double DropOnTop = 50;
    private TimeSpan _junkStepSince = Never;
    private long _junkStepDrop;

    /// <summary>With an unwanted item this close (metres) the pickup key isn't pressed in a fight, and an ordinary
    /// wanted item is stepped right onto before it is.</summary>
    internal const double JunkClearMetres = 3;

    internal static bool JunkClose(GameState state) => state.JunkNearMetres is double j && j <= JunkClearMetres;

    /// <summary>Why the pickup key was pressed last (told when an unwanted item comes into the bag).</summary>
    internal volatile string LastPickupWhy = "bilinmiyor";
    /// <summary>Where the items lay round the character at the last press of the pickup key (screen pixels from it).</summary>
    internal volatile string LastPickupScene = "";
    /// <summary>The pickup key goes out walking on (told in the log).</summary>
    internal volatile bool PickWalking;

    /// <summary>"istenen 38 px; çöp: 22 px, 61 px; 2 mob dibimizde" — for the log line when junk came in anyway.</summary>
    internal static string PickScene(GameState state, Point? wanted)
    {
        double cx = state.Width / 2.0, cy = state.Height / 2.0;
        int Px(Point at) => (int)Math.Round(Math.Sqrt(Math.Pow(at.X - cx, 2) + Math.Pow(at.Y - cy, 2)));
        var junk = state.Junk.Select(Px).Where(d => d <= state.Height / 6).Order().Take(4).ToList();
        int dying = state.Targets.Count(t => t.Distance <= DropsAtFeet);
        return (wanted is Point w ? $"istenen {Px(w)} px" : "istenen ayak dibinde") +
               (junk.Count > 0 ? "; çöp: " + string.Join(", ", junk.Select(d => $"{d} px")) : "; yakında çöp görünmüyordu") +
               (dying > 0 ? $"; {dying} mob dibimizde" : "");
    }

    private TaskCompletionSource<bool>? _firstPickup;
    private TimeSpan _pickupObservedAt, _pickupExpires;
    internal Func<GameState?>? LatestState { get; init; }
    /// <summary>The pickup key goes out for this item just now.</summary>
    internal Action<long>? PickPressed { get; init; }

    private void CheckSecondPickup(GameState state, BotProfile p, List<BotAction> actions)
    {
        if (_firstPickup == null) return;
        if (p.PickUpDrops || state.Dead || state.Typing || state.WindowsUnreadable || state.PopupTarget != null || state.Time >= _pickupExpires)
        {
            _firstPickup = null;
            return;
        }
        if (!_firstPickup.Ended()) return;
        if (_pickupObservedAt == Never && _firstPickup.Sent())
        {
            _pickupObservedAt = state.Time;
            return;
        }
        if (state.Time == _pickupObservedAt) return;
        bool sent = _firstPickup.Sent();
        _firstPickup = null;
        if (sent && state.NearbyPickupId is long item)
            actions.Add(new KeyTapAction(p.Keys.Pickup) { StillWanted = () => LatestState?.Invoke() is { Dead: false, Typing: false, WindowsUnreadable: false, PopupTarget: null } live && live.NearbyPickupId == item && live.Time < _pickupExpires });
    }

    private void FinishFight(BotProfile p, List<BotAction> actions, TimeSpan now)
    {
        if (!_wasFighting)
            return;
        _wasFighting = false;
        Cycles++;
        // The pickup key takes whatever lies closest, also what the loot choices leave out (seen:
        // cheap armour taken with "only items worth ≥ 5000"): pressed only with a wanted item around.
        // The bot walks to farther items itself. Once only: a second press took the next closest item,
        // mostly junk (2026-11-30: bows and daggers for a warrior, the bag emptied every 15 minutes).
        if (!p.PickUpDrops)
        {
            _firstPickup = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _pickupObservedAt = Never;
            _pickupExpires = now + Ms(2000);
            actions.Add(new KeyTapAction(p.Keys.Pickup) { Completion = _firstPickup });
            LastPickupWhy = "eşya toplama kapalıyken dövüş sonu";
            LastPickupScene = "";
        }
        // With picking up on, nothing is pressed here: the mob just killed drops its junk at our feet this very moment, and
        // that was taken (2026-12-17). A wanted item is walked to right after.
        _lastLootTap = now;
    }

    private void SetMoves(HashSet<Keys> wanted, BotProfile p, List<BotAction> actions, bool refresh)
    {
        foreach (var key in _heldMoves.Where(k => !wanted.Contains(k)).ToList())
        {
            actions.Add(new KeyUpAction(key));
            _heldMoves.Remove(key);
        }
        foreach (var key in wanted)
            if (_heldMoves.Add(key) || refresh)
                actions.Add(new KeyDownAction(key));
    }

    private void SetAttack(bool on, BotProfile p, List<BotAction> actions, bool refresh)
    {
        if (on && (!_attackHeld || refresh))
        {
            actions.Add(new KeyDownAction(p.Keys.Attack));
            _attackHeld = true;
        }
        else if (!on && _attackHeld)
        {
            actions.Add(new KeyUpAction(p.Keys.Attack));
            _attackHeld = false;
            _attackReleasedAt = _tickTime;
        }
    }
}
