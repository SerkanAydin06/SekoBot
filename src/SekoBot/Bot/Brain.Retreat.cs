using SekoBot.Memory;
using SekoBot.Config;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// Running low on HP potions: stop fighting, walk away from the mobs (away from the ones close
/// by, those attacking us count double) until nothing is near and nothing attacks us for 3 s,
/// then stop the bot there — so the character isn't killed once the potions run out.
/// <para>
/// Only potions going down to the limit while the bot runs count: when there were too few
/// already at the start (or the potion key isn't used), the bot just warns once.
/// </para>
/// </summary>
internal sealed partial class Brain
{
    private bool _retreating, _potionsWereEnough, _potionWarned;
    private TimeSpan _quietSince = Never;

    /// <summary>Set by the engine when the bag is full and there are items to throw away: fight
    /// what attacks us, gather nothing new, then get away from the mobs to a quiet spot.</summary>
    public bool WantsClean
    {
        get => _wantsClean;
        set
        {
            _wantsClean = value;
            if (!value)
                ReadyToClean = _cleanNoted = false;
        }
    }
    private bool _wantsClean, _cleanNoted;

    /// <summary>
    /// Set by the engine before something that leaves the character standing (an update of PARDUS, a break out of the
    /// game): why, in words. The same as for throwing: fight what attacks us, gather nothing new, get to a quiet spot
    /// (seen 2026-11-27: stopped for an update among the mobs, found dead three times after it). Null: not wanted.
    /// </summary>
    public string? WantsQuietFor
    {
        get => _wantsQuietFor;
        set
        {
            _wantsQuietFor = value;
            _quietNoted = false;
            if (value == null && !_wantsClean)
                ReadyToClean = false;
        }
    }
    private string? _wantsQuietFor;
    private bool _quietNoted;

    /// <summary>Quiet spot reached (nothing near, nothing attacking for 3 s): the engine can open the bag.</summary>
    public bool ReadyToClean { get; private set; }

    /// <summary>Throwing was cut short (attacked): fight, then find a quiet spot again.</summary>
    public void CleanInterrupted()
    {
        ReadyToClean = false;
        _quietSince = Never;
    }

    private void ResetRetreat()
    {
        _retreating = _potionsWereEnough = _potionWarned = false;
        _quietSince = Never;
        _fleeing = _backPending = _dropping = _fellFast = false;
        _hpSeen.Clear();
        _backAt = _revivedAt = _lastDangerAt = _calmFrom = Never;
        _dangers = 0;
        _fleeSince = _fleeQuietSince = Never;
        WantsClean = false;
        WantsQuietFor = null;
    }

    // ── In danger: HP low with several mobs on us ──

    /// <summary>Running away at most this long at a time (then fight again: running forever loses the area).</summary>
    internal const int FleeMaxMs = 20_000;
    private bool _fleeing;
    /// <summary>Getting away from the mobs now.</summary>
    internal bool Fleeing => _fleeing;
    private double _fleeUntil;
    /// <summary>The way walked away along last (kept while it is about as good: no wavering between two).</summary>
    private (double X, double Y)? _awayWay;

    /// <summary>Back from a trip (the mobs met on the way are after us), or just revived among the mobs: for a while nothing
    /// new is gathered and we get away with more HP left. 2026-12-20 04:28: home from the sale with HP at 41 % and 8 mobs
    /// after it, fought on at once, dead 5 s later; revived with little HP among them and killed four more times.</summary>
    internal const int BackFromTripMs = 40_000, JustRevivedMs = 25_000;
    internal const double CarefulFleeAt = 0.5, BackFromTripHp = 0.95;
    internal const int BackFleeFrom = 5, BackPullMost = 5;
    private volatile bool _backPending;
    private TimeSpan _backAt = Never, _revivedAt = Never;

    /// <summary>The engine walked the character home from a trip.</summary>
    internal void BackFromTrip() => _backPending = true;

    private bool JustBack(TimeSpan now) => _backAt != Never && now - _backAt < Ms(BackFromTripMs);

    // Seen 2026-12-24 (88 dangers of four bots): every third came within 3 minutes of the one before, one of them the fifth in
    // a row and deadly: HP only just back, the next group gathered. So from the second on, HP nearly full first, then small groups.
    internal const int DangerAgainMs = 180_000, CalmMs = 45_000;
    internal const double CalmFleeUntil = 0.8;
    private TimeSpan _lastDangerAt = Never, _calmFrom = Never;
    private int _dangers;

    /// <summary>For a while only small groups, and those with HP full: home from a trip, or in danger again and again.</summary>
    private bool Careful(TimeSpan now) => JustBack(now) || _calmFrom != Never && now - _calmFrom < Ms(CalmMs);

    // Seen 2026-12-24 (45 times getting away in two days): it helped nearly every time (HP back in ~6 s), but began with HP
    // at 5–25 % when it fell fast (15 mobs: 43 % → 0 in 8 s). So how fast it falls counts too.
    private readonly Queue<(TimeSpan At, double Hp)> _hpSeen = [];
    private bool _dropping;
    /// <summary>Got away since HP fell fast: for <see cref="LearnPullSize"/>, which looks a tick later. A potion may have worked by
    /// then (2027-01-02 08:44: %47 with 9 on us, back up within 2 s): the danger was not counted and 7 were gathered on.</summary>
    private bool _fellFast;
    /// <summary>This many on us, HP under this, and as it falls now this little left in this long: away at once.</summary>
    internal const int DropFrom = 5, DropLookMs = 2500, DropAheadMs = 2500;
    internal const double DropBelow = 0.6, DropLeft = 0.1;

    private void SeeHp(TimeSpan now, double? hp)
    {
        if (hp is not double seen)
            return;
        _hpSeen.Enqueue((now, seen));
        while (_hpSeen.Peek().At < now - Ms(DropLookMs))
            _hpSeen.Dequeue();
    }

    private bool FallsFast(TimeSpan now, double hp)
    {
        if (hp >= DropBelow || _hpSeen.Count < 3 || now - _hpSeen.Peek().At is var over && over < Ms(DropLookMs * 0.6))
            return false;
        double perMs = (_hpSeen.Peek().Hp - hp) / over.TotalMilliseconds;
        return hp - perMs * DropAheadMs < DropLeft;
    }

    /// <summary>With this little HP and this many on us we get away.</summary>
    private bool InDanger(double hp, int attackers, BotProfile p, TimeSpan now) =>
        hp < p.FleeAtHp && attackers >= 3 || (_dropping = attackers >= DropFrom && FallsFast(now, hp))
        || hp < CarefulFleeAt && (Careful(now) && attackers >= BackFleeFrom || _revivedAt != Never && now - _revivedAt < Ms(JustRevivedMs) && attackers >= 1);
    private TimeSpan _fleeSince = Never, _fleeQuietSince = Never;

    /// <summary>Seen in the game: 9 aggressive mobs took HP from 1071 to 0 in 10 s while the bot kept
    /// hitting. Below FleeAtHp with 3 or more on us, the bot stops hitting and walks away from them
    /// (potions keep being drunk), until HP is above FleeUntilHp, nothing hits us for 2 s, or 20 s passed.</summary>
    /// <returns>True when this tick was spent getting away.</returns>
    private bool FleeTick(GameState state, BotProfile p, List<BotAction> actions)
    {
        var now = state.Time;
        SeeHp(now, state.Hp);
        if (state.Hp is not < DropBelow)
            _dropping = false;
        int attackers = Math.Max(state.Attackers.Count, state.Targets.Count(t => t.AttacksMe));
        if (!_fleeing)
        {
            if (p.FleeAtHp <= 0 || !p.NavigateMode || state.Hp is not double low || !InDanger(low, attackers, p, now))
                return false;
            _fleeing = true;
            _fellFast = _dropping;
            // Begun early: not over again the next moment.
            _dangers = _lastDangerAt != Never && now - _lastDangerAt < Ms(DangerAgainMs) ? _dangers + 1 : 1;
            _lastDangerAt = now;
            _fleeUntil = Math.Max(p.FleeUntilHp, _dangers > 1 ? CalmFleeUntil : Math.Min(0.8, low + 0.2));
            _awayWay = null;
            _fleeSince = now;
            _fleeQuietSince = Never;
            actions.Add(new NoteAction($"Tehlike: can %{low * 100:0}, {attackers} mob saldırıyor; dövüş bırakılıp uzaklaşılıyor ({(_dropping ? "can hızla düşüyordu" : low < p.FleeAtHp ? "can sınırın altında" : "temkinli: yoldan dönüş, art arda tehlike ya da yeni doğuş")})."));
        }
        if (attackers == 0)
        {
            if (_fleeQuietSince == Never)
                _fleeQuietSince = now;
        }
        else
            _fleeQuietSince = Never;
        bool better = state.Hp is double hp && hp >= _fleeUntil;
        bool quiet = _fleeQuietSince != Never && now - _fleeQuietSince >= Ms(2000);
        if (better || quiet || now - _fleeSince >= Ms(FleeMaxMs))
        {
            _fleeing = false;
            if (_dangers > 1)
            {
                _calmFrom = now;
                actions.Add(new NoteAction($"Kısa sürede {_dangers}. tehlike; bir süre can dolmadan yeni grup toplanmayacak."));
            }
            actions.Add(new NoteAction(better ? "Can toparlandı; dövüşe dönülüyor." : quiet ? "Kimse saldırmıyor; devam." : "Kaçmak işe yaramadı; yeniden dövüşülüyor."));
            return false;
        }
        bool refresh = now - _lastKeyRefresh >= Ms(1000);
        if (refresh)
            _lastKeyRefresh = now;
        _tickTime = now;
        SetAttack(false, p, actions, refresh);
        FinishFight(p, actions, now);
        GetAway(state, p, actions, refresh);
        return true;
    }

    /// <summary>Stopping for an update the character stands ~17 s without the bot (2026-12-20 03:58: stopped with HP
    /// not full, a mob came by, dead before PARDUS was back): HP this full first, waited for at most this long.</summary>
    internal const double QuietHp = 0.9;
    internal const int QuietHpMostMs = 30_000;
    private TimeSpan _quietHpSince = Never;

    /// <summary>A special item in sight is picked up before going off to empty the bag (for at most this long): 2027-01-01 06:32 a
    /// skill book fell 8 s after the bot left for a quiet spot, 90 s of throwing later it was gone.</summary>
    internal const int SpecialFirstMs = 45_000;
    private TimeSpan _specialFirstSince = Never;

    private bool SpecialFirst(GameState state, BotProfile p)
    {
        if (ReadyToClean || !p.PickUpDrops || !state.Drops.Concat(state.FarDrops.Where(d => NearArea(d, p))).Any(d => d.Special && !_ignoredDrops.ContainsKey(d.Id)))
            return false;
        if (_specialFirstSince == Never)
            _specialFirstSince = state.Time;
        return state.Time - _specialFirstSince < Ms(SpecialFirstMs);
    }

    /// <returns>True when this tick was spent getting to a quiet spot for throwing items away.</returns>
    private bool CleanTick(GameState state, BotProfile p, List<BotAction> actions)
    {
        if (!WantsClean && WantsQuietFor == null || !p.NavigateMode)
        {
            _specialFirstSince = _clearOfWantedSince = Never;
            return false;
        }
        if (SpecialFirst(state, p))
        {
            _quietSince = Never;
            return false;
        }
        // Whatever attacks us is fought first (the usual fighting; nothing new is gathered).
        if (state.Attackers.Count > 0 || state.Targets.Any(t => t.AttacksMe))
        {
            ReadyToClean = false;
            _quietSince = Never;
            return false;
        }
        var now = state.Time;
        bool refresh = now - _lastKeyRefresh >= Ms(1000);
        if (refresh)
            _lastKeyRefresh = now;
        _tickTime = now;
        if (WantsClean && !_cleanNoted)
            actions.Add(new NoteAction("Envanter boşaltılacak: moblardan uzak, sakin bir yere çekiliniyor."));
        else if (!WantsClean && WantsQuietFor is { } why && !_quietNoted)
            actions.Add(new NoteAction($"{why}: etraftaki moblar bitirildi, moblardan uzak sakin bir yere çekiliniyor."));
        _cleanNoted = WantsClean || _cleanNoted;
        _quietNoted = true;
        SetAttack(false, p, actions, refresh);
        FinishFight(p, actions, now);
        if (WantsClean && ClearOfWanted(state, p, actions, refresh))
            return true;
        if (!GetAway(state, p, actions, refresh))
            _quietHpSince = Never;
        else if (WantsClean || WantsQuietFor == null || state.Hp is not double hp || hp >= QuietHp)
            ReadyToClean = true;
        else
        {
            if (_quietHpSince == Never)
                _quietHpSince = now;
            ReadyToClean |= now - _quietHpSince >= Ms(QuietHpMostMs);
        }
        return true;
    }

    /// <summary>The junk isn't thrown this close (4 m) to a special item still lying there, the step away from it at most this long.</summary>
    internal const double ThrowClearOfWanted = 400;
    internal const int ClearOfWantedMostMs = 5_000;
    private TimeSpan _clearOfWantedSince = Never;

    /// <summary>
    /// In the quiet spot, a special item that didn't fit the full bag close by: a few steps away from it before throwing.
    /// 2027-01-02 20:41: the junk was thrown onto it, the pickup key then took the junk first and filled the bag again, five
    /// times in 90 s, and the item was lost.
    /// </summary>
    /// <returns>True while stepping away.</returns>
    private bool ClearOfWanted(GameState state, BotProfile p, List<BotAction> actions, bool refresh)
    {
        var now = state.Time;
        if (ReadyToClean || !p.PickUpDrops || _quietSince == Never || now - _quietSince < Ms(3000) || state.Position is not Vec3 me)
            return false;
        var near = state.Drops.Where(d => d.Special && d.At is Vec3 at && at.DistanceXY(me) < ThrowClearOfWanted)
            .OrderBy(d => d.At!.Value.DistanceXY(me)).FirstOrDefault();
        if (near.Id == 0)
            return false;
        if (_clearOfWantedSince == Never)
            _clearOfWantedSince = now;
        if (now - _clearOfWantedSince >= Ms(ClearOfWantedMostMs))
            return false;
        double dx = state.Width / 2.0 - near.Spot.X, dy = state.Height / 2.0 - near.Spot.Y, length = Math.Sqrt(dx * dx + dy * dy);
        // Right on top of it: any way will do.
        SetMoves(length < 1 ? [p.Keys.MoveBack] : Towards(dx / length * 100, dy / length * 100, 38, p), p, actions, refresh);
        return true;
    }

    /// <summary>
    /// Walks away from the mobs close by (those attacking us count double). True once nothing has
    /// been near and nothing has attacked us for 3 s (then the character stands still).
    /// </summary>
    private bool GetAway(GameState state, BotProfile p, List<BotAction> actions, bool refresh)
    {
        var now = state.Time;
        double cx = state.Width / 2.0, cy = state.Height / 2.0, danger = state.Height * 0.35;
        double ex = 0, ey = 0;
        int close = 0;
        foreach (var mob in state.MobCandidates)
        {
            double dx = cx - mob.X, dy = cy - mob.Y, d = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
            if (d > danger)
                continue;
            close++;
            double weight = (state.Attackers.Contains(mob) ? 2 : 1) / d;
            ex += dx / d * weight;
            ey += dy / d * weight;
        }

        if (close == 0 && state.Attackers.Count == 0)
        {
            // Nothing near, nothing hitting us: wait a moment to be sure.
            SetMoves([], p, actions, refresh);
            if (_quietSince == Never)
                _quietSince = now;
            return now - _quietSince >= Ms(3000);
        }
        _quietSince = Never;
        double length = Math.Sqrt(ex * ex + ey * ey);
        // On the map: away from the mobs along open ground (seen: straight away from them up a mountain, stuck).
        if (OpenWayAway(state) is var (wx, wy) && state.Camera is CameraView camera)
        {
            var (right, up) = camera.ToScreenDirection(wx, wy);
            double l = Math.Max(1e-6, Math.Sqrt(right * right + up * up));
            SetMoves(Towards(right / l * 100, -up / l * 100, 38, p), p, actions, refresh);
        }
        else if (length > 0)
            SetMoves(Towards(ex / length * 100, ey / length * 100, 38, p), p, actions, refresh);
        else if (_heldMoves.Count == 0)
            SetMoves([p.Keys.MoveForward], p, actions, refresh); // hit from somewhere off screen: keep going
        if (Phase != BotPhase.Moving)
            Enter(BotPhase.Moving, now);
        _movingSince = Never;
        CheckBlocked(state, p, actions);
        return false;
    }

    /// <summary>How far ahead (world units, 7 m) a way away from the mobs must be open.</summary>
    internal const double AwayAhead = 700;

    /// <summary>
    /// The world direction away from the mobs close by that leads over open ground (no slope, rock or tree within
    /// <see cref="AwayAhead"/>, inside the area when there is one): of 16 directions the one most away from them.
    /// Null when the map isn't known or no mob is near.
    /// </summary>
    private (double X, double Y)? OpenWayAway(GameState state)
    {
        if (TerrainHere(state) is not { } map || state.Position is not Vec3 me)
            return null;
        double ax = 0, ay = 0;
        foreach (var t in state.Targets)
            if (t.Position is Vec3 m && m.DistanceXY(me) < 1500)
            {
                double d = Math.Max(1, m.DistanceXY(me)), w = (t.AttacksMe ? 2 : 1) / d;
                ax += (me.X - m.X) / d * w;
                ay += (me.Y - m.Y) / d * w;
            }
        double al = Math.Sqrt(ax * ax + ay * ay);
        if (al <= 0)
            return null;
        ax /= al;
        ay /= al;
        (double X, double Y)? best = null;
        double bestScore = double.MinValue, bestAway = -1;
        var sleeping = state.Bodies.Where(b => b.Asleep && !b.Player).Select(b => (X: b.At.X - me.X, Y: b.At.Y - me.Y)).ToList();
        for (int i = 0; i < 16; i++)
        {
            double angle = i * Math.PI / 8, dx = Math.Cos(angle), dy = Math.Sin(angle);
            var to = new Vec3(me.X + dx * AwayAhead, me.Y + dy * AwayAhead, me.Z);
            if (!map.LineClear(me, to))
                continue;
            double away = dx * ax + dy * ay, score = away;
            // Not through the sleeping ones: they'd come too (seen: 8 after us, 6 s later 15).
            score -= Math.Min(1.2, 0.4 * sleeping.Count(s => s.X * dx + s.Y * dy is > 0 and < AwayAhead + 200 && Math.Abs(s.X * dy - s.Y * dx) < MobRoom));
            if (_awayWay is var (lx, ly))
                score += 0.2 * (dx * lx + dy * ly);
            if (_home is Vec3 home && _profile().LeashMeters > 0 && to.DistanceXY(home) > _profile().LeashMeters * 100)
                score -= 0.5; // out of the area: only if nothing better
            if (score > bestScore)
            {
                bestScore = score;
                bestAway = away;
                best = (dx, dy);
            }
        }
        return _awayWay = bestAway > -0.2 ? best : null;
    }

    /// <returns>True when this tick was spent getting away.</returns>
    private bool RetreatTick(GameState state, BotProfile p, List<BotAction> actions)
    {
        if (p.RetreatAtPotions <= 0 || state.HpPotionsLeft is not int left)
            return false;
        // Farmed on sparingly until there is yang for more (see SavingTick), or a trip for them is about to begin. Seen 2027-01-01
        // 06:57: the yang was there but the trip had just failed (stuck on the way) — not saving, so stopped for good at 4 potions.
        if (state.SavePotions || state.BuysPotions)
            return _retreating = false;
        if (left > p.RetreatAtPotions)
        {
            _potionsWereEnough = true;
            _retreating = false; // refilled
            return false;
        }
        if (!_potionsWereEnough)
        {
            if (!_potionWarned)
                actions.Add(new NoteAction($"Uyarı: HP iksiri az ({left}). Bot başladığında da az olduğu için kaçma yapılmayacak."));
            _potionWarned = true;
            return false;
        }

        var now = state.Time;
        if (!_retreating)
        {
            _retreating = true;
            _quietSince = Never;
            actions.Add(new NoteAction($"HP iksiri azaldı ({left} kaldı); moblardan uzaklaşılıyor."));
        }
        if (!p.NavigateMode)
        {
            actions.Add(new StopAction($"HP iksiri azaldı ({left} kaldı)"));
            return true;
        }

        bool refresh = now - _lastKeyRefresh >= Ms(1000);
        if (refresh)
            _lastKeyRefresh = now;
        _tickTime = now;
        SetAttack(false, p, actions, refresh);
        FinishFight(p, actions, now);
        // Nothing near, nothing hitting us for 3 s: stop here.
        if (GetAway(state, p, actions, refresh))
            actions.Add(new StopAction($"HP iksiri azaldı ({left} kaldı); moblardan uzak, güvenli bir yerde durdu"));
        return true;
    }
}
