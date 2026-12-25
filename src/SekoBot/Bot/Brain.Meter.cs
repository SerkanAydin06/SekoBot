using SekoBot.Config;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>How steadily the character walks, told in the log every ten minutes: turning back, stopping and starting, pushing
/// against something (so that wobbling is seen in the game too, not only in the trials).</summary>
internal sealed partial class Brain
{
    internal const int MeterEveryMs = 600_000, MeterQuickMs = 2000;
    private TimeSpan _meterSince = Never, _meterLast = Never, _meterWalkedAt = Never, _meterChangedAt = Never;
    private int _meterWay = -1, _meterBack, _meterStops;
    private bool _meterStanding = true;
    private double _meterWalked, _meterStuck;
    /// <summary>What the character pushes against without moving, in words (<see cref="StuckVideos"/>); null: it isn't held up.</summary>
    private string? _blockedBy;

    /// <summary>Taken once: a look the brain didn't think in (at the bag, say) counts for nothing.</summary>
    internal string? TakeBlockedBy()
    {
        string? by = _blockedBy;
        _blockedBy = null;
        return by;
    }

    private void MeterTick(GameState state, BotProfile p, List<BotAction> actions)
    {
        var now = state.Time;
        _blockedBy = null;
        if (!p.NavigateMode || state.Position == null)
            return;
        double step = _meterLast == Never || now - _meterLast > Ms(1000) ? 0 : (now - _meterLast).TotalSeconds;
        _meterLast = now;
        if (_meterSince == Never)
            _meterSince = now;
        int way = HeldWay(p);
        if (way >= 0)
        {
            _meterWalked += step;
            if (state.Walking == false && now - _attackReleasedAt >= Ms(700))
            {
                _meterStuck += step;
                _blockedBy = StuckVideos.InFront(state.Position.Value, HeldDirection(state), state.Bodies, KnownObstacles(state));
            }
            if (_meterWay >= 0 && Steering.Apart(way, _meterWay) >= 3 && now - _meterWalkedAt < Ms(MeterQuickMs))
                _meterBack++;
            _meterWay = way;
            _meterWalkedAt = now;
        }
        bool standing = way < 0 && !_attackHeld;
        if (standing != _meterStanding)
        {
            if (_meterChangedAt != Never && now - _meterChangedAt < Ms(MeterQuickMs))
                _meterStops++;
            _meterChangedAt = now;
            _meterStanding = standing;
        }
        if (now - _meterSince < Ms(MeterEveryMs))
            return;
        double minutes = (now - _meterSince).TotalMinutes;
        actions.Add(new NoteAction($"📏 Hareket (dakikada): {_meterBack / minutes:0.0} ters dönüş, {_meterStops / minutes:0.0} dur-kalk, " +
                                   $"{_meterStuck / minutes:0.0} sn takılı, {_meterWalked / minutes:0} sn yürüme"
                                   + (_gathers > 0 ? $"; {_gathers / minutes:0.0} toplama (ort. {_gatherSec / _gathers:0} sn, {(double)_gatherMobs / _gathers:0.0} mob)." : ".")));
        (_gathers, _gatherMobs, _gatherSec) = (0, 0, 0);
        _meterSince = now;
        _meterBack = _meterStops = 0;
        _meterWalked = _meterStuck = 0;
    }
}
