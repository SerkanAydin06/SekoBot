using SekoBot.Config;
using SekoBot.Memory;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// Staying in the area the bot was started in, and not getting stuck on trees and rocks.
/// <para>
/// Area: the character's position comes from memory. The first position is "home"; when the
/// character is further than LeashMeters from it, the bot walks back (still fighting mobs that are
/// right next to it) until it is well inside again. The camera from memory tells which keys walk
/// towards home.
/// </para>
/// <para>
/// Stuck: while W/A/S/D are held the character should be moving. If it hasn't for BlockedMs,
/// something is in the way: step to the side for a moment (alternating sides) and carry on.
/// </para>
/// </summary>
internal sealed partial class Brain
{
    private Vec3? _home;
    private bool _returning;

    private TimeSpan _sidestepUntil = Never, _notMovingSince = Never, _movingOkSince = Never;
    /// <summary>When walking (re)started and when the attack key was let go: the character needs
    /// a moment to get going (it finishes its swing first), that's not being stuck.</summary>
    private TimeSpan _walkStartedAt = Never, _blockCheckedAt = Never, _attackReleasedAt = Never;
    private HashSet<Keys> _sidestepKeys = [];
    private int _sidesteps;
    /// <summary>Where the character got held up and since when (it hasn't got 3 m away since); the camera was moved.</summary>
    private Vec3? _pinnedAt;
    private TimeSpan _pinnedSince = Never, _pinnedLast = Never;
    private bool _cameraMoved;
    /// <summary>Where the character stood still (not 1 m away since) and since when; the camera's tries there.</summary>
    private Vec3? _stillAt;
    private TimeSpan _stillSince = Never, _cameraAt = Never;
    private int _cameraTries;

    /// <summary>Short text for the UI: where the bot is relative to its starting area.</summary>
    public string AreaStatus =>
        _profile().LeashMeters <= 0 || !_profile().NavigateMode ? "Alan sınırı kapalı"
        : _home == null ? "Başlangıç noktası alınıyor"
        : _returning ? "Alana geri dönülüyor"
        : "Alanın içinde";

    private void ResetLeash()
    {
        _home = null;
        _returning = false;
    }

    private void StepAside(HashSet<Keys> keys, TimeSpan now, int ms)
    {
        _sidestepKeys = keys;
        _sidestepUntil = now + Ms(ms);
    }

    /// <summary>
    /// Call right after setting the walking keys. When the character hasn't moved for BlockedMs
    /// although we walk, step sideways for SidestepMs.
    /// </summary>
    /// <param name="mobClose">A mob is right in front of us: walking into it isn't being stuck.</param>
    /// <returns>True when a side step was started.</returns>
    private bool CheckBlocked(GameState state, BotProfile p, List<BotAction> actions, bool mobClose = false)
    {
        var now = state.Time;
        if (_blockCheckedAt == Never || now - _blockCheckedAt > Ms(300))
            _walkStartedAt = now; // not walking a moment ago: just started
        _blockCheckedAt = now;
        bool settling = now - _walkStartedAt < Ms(1000) || now - _attackReleasedAt < Ms(1200);
        if (state.Walking is not bool moving || _heldMoves.Count == 0 || mobClose || settling)
        {
            _notMovingSince = Never;
            return false;
        }
        if (moving)
        {
            _notMovingSince = Never;
            if (_movingOkSince == Never)
                _movingOkSince = now;
            else if (now - _movingOkSince >= Ms(3000))
            {
                _sidesteps = 0; // walking freely again
                _stillAt = null;
                if (_cameraMoved)
                {
                    // The camera as it was: straight down, from far.
                    _cameraMoved = false;
                    PressFor(p.Keys.CameraTop, now, p.CameraSetupHoldMs);
                    PressFor(p.Keys.ZoomOut, now, p.CameraSetupHoldMs);
                }
            }
            return false;
        }
        _movingOkSince = Never;
        if (_notMovingSince == Never)
        {
            _notMovingSince = now;
            return false;
        }
        if (now - _notMovingSince < Ms(p.BlockedMs))
            return false;

        // Something is in the way: step to the side, the other side next time. Walking to a mob:
        // remember the spot, the next choice avoids going this way again.
        if (_walkGoal != null)
            StuckHere(state, solid: true);
        else if (_way != null || Traveling)
            StuckOnWay(state);
        _sidesteps++;
        if (state.Position is Vec3 me)
        {
            if (_pinnedAt is not Vec3 pin || pin.DistanceXY(me) > BotEngine.PinnedSamePlace || now - _pinnedLast > Ms(15000))
            {
                _pinnedAt = me;
                _pinnedSince = now;
            }
            _pinnedLast = now;
            if (now - _pinnedSince >= BotEngine.PinnedStopAfter)
            {
                actions.Add(new StopAction(BotEngine.PinnedStop(state.MapName ?? "", me, now - _pinnedSince)));
                return true;
            }
        }
        // The camera only as the last resort: the character's place unchanged (not 1 m) for 20 s whatever the side
        // steps did (in some places the camera catches on a building and the character can't walk until it is moved;
        // the user: "kamera ile oynayınca düzeliyor" — but "moblar yan yana duruyor, bi süre denesin"). Tilted down (T) or
        // turned (E) by turns, a few seconds apart.
        if (state.Position is Vec3 here && (_stillAt is not Vec3 still || still.DistanceXY(here) > BotEngine.FrozenMoves))
        {
            _stillAt = here;
            _stillSince = now;
            _cameraTries = 0;
        }
        if (_stillAt != null && now - _stillSince >= BotEngine.CameraAfter && _cameraTries < BotEngine.CameraTriesMost
            && (_cameraAt == Never || now - _cameraAt >= Ms(2500)))
        {
            _cameraTries++;
            _cameraAt = now;
            // Tilted down (T) and turned (E) by turns: only these get it free (the user).
            bool down = _cameraTries % 2 == 1;
            PressFor(down ? p.Keys.CameraDown : p.Keys.RotateCamera, now, down ? 500 : _cameraTries % 4 == 0 ? 1200 : 600);
            _cameraMoved = true;
            actions.Add(new NoteAction($"📷 Karakter {(now - _stillSince).TotalSeconds:0} sn'dir hiç kıpırdamıyor; kamera {(down ? "yere doğru indirildi" : "çevrildi")} ({_cameraTries}. deneme)."));
        }
        bool vertical = _heldMoves.Contains(p.Keys.MoveForward) || _heldMoves.Contains(p.Keys.MoveBack);
        bool first = _sidesteps % 2 == 1;
        var side = vertical ? (first ? p.Keys.MoveRight : p.Keys.MoveLeft) : (first ? p.Keys.MoveForward : p.Keys.MoveBack);
        if (_sidesteps == 1)
            actions.Add(new NoteAction("Bir şeye takıldı; yandan dolanılıyor."));
        StepAside([side], now, p.SidestepMs);
        SetMoves([side], p, actions, refresh: false);
        _notMovingSince = Never;
        return true;
    }

    /// <summary>A mob inside the area (a little margin, so the fight doesn't end right at the edge),
    /// or one attacking us. True when the area limit is off or not known yet.</summary>
    private bool InArea(TargetInfo t, BotProfile p) =>
        p.LeashMeters <= 0 || _home is not Vec3 home || t.Position is not Vec3 at || t.AttacksMe
        // The one gone for already is kept to the very edge (a mob strolling along it was gone for and left by turns).
        || at.DistanceXY(home) <= p.LeashMeters * 100 * (t.Id == _targetId ? 1.0 : 0.9);

    /// <returns>True when the area logic drove this tick (walking home).</returns>
    private bool LeashTick(GameState state, BotProfile p, List<BotAction> actions, bool refresh, bool mobNextToUs)
    {
        if (p.LeashMeters <= 0 || state.Position is not Vec3 position)
            return false;
        var now = state.Time;
        if (_home is not Vec3 home)
        {
            _home = position;
            actions.Add(new NoteAction("Başlangıç yeri kaydedildi; bu alanda kalınacak."));
            return false;
        }
        double metres = position.DistanceXY(home) / 100;
        if (metres > p.LeashMeters && !_returning)
        {
            _returning = true;
            actions.Add(new NoteAction("Alan sınırı aşıldı; başlangıç yerine dönülüyor."));
            // A group being walked to is dropped, not given up as unreachable: the walk home stopped it,
            // not a wall (recorded on c3: a gathering, the area left, then "Gruba ulaşılamadı" — ~half the tries).
            DropPull(now);
        }
        else if (metres < p.LeashMeters * 0.5 && _returning)
        {
            _returning = false;
            actions.Add(new NoteAction("Başlangıç alanına dönüldü."));
        }

        // Too far from home: walk back (a mob right next to us is fought first).
        if (!_returning || mobNextToUs || state.Camera is not CameraView camera)
            return false;
        var (right, up) = camera.ToScreenDirection(home.X - position.X, home.Y - position.Y);
        double sx = right, sy = -up; // screen y grows downwards
        double length = Math.Sqrt(sx * sx + sy * sy);
        SetAttack(false, p, actions, refresh);
        FinishFight(p, actions, now);
        SetMoves(Around(state, sx, sy, length * 0.38, p, to: home), p, actions, refresh);
        Did($"↩ Alana dönülüyor ({position.DistanceXY(home) / 100:0} m)");
        if (Phase != BotPhase.Moving)
            Enter(BotPhase.Moving, now);
        _movingSince = Never; // not chasing a mob, no "can't reach" give-up
        CheckBlocked(state, p, actions);
        return true;
    }
}
