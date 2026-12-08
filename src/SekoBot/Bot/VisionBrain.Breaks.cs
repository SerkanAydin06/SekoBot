using SekoBot.Config;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: a short break now and then, as in the memory mode (the setting "Kısa mola"): every BreakEveryMin
/// minutes (±20 %), at a calm moment (nothing hitting, no target, no mob close, not gathering or taking an item), the
/// keys let go and the character stands still for BreakSeconds (±25 %). Hit meanwhile: the break ends at once.
/// </summary>
internal sealed partial class VisionBrain
{
    private readonly Random _breakRandom = new();
    private TimeSpan _nextBreak = Never, _breakUntil = Never;

    /// <summary>Standing still on a break now.</summary>
    public bool OnBreak => _breakUntil != Never;

    private void ResetBreaks(TimeSpan now, BotProfile p)
    {
        _breakUntil = Never;
        _nextBreak = now + TimeSpan.FromMinutes(p.BreakEveryMin * (0.8 + 0.4 * _breakRandom.NextDouble()));
    }

    /// <returns>True while on a break (nothing else done this tick but the potions).</returns>
    private bool BreakTick(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions, bool hit)
    {
        if (!p.Breaks || p.BreakEveryMin <= 0)
        {
            _nextBreak = _breakUntil = Never;
            return false;
        }
        if (_nextBreak == Never)
            ResetBreaks(now, p);
        if (_breakUntil != Never)
        {
            if (hit)
            {
                actions.Add(new NoteAction("☕ Mola bitti: bir mob vuruyor."));
                ResetBreaks(now, p);
                return false;
            }
            if (now < _breakUntil)
            {
                Release(actions, p);
                return true;
            }
            actions.Add(new NoteAction("☕ Mola bitti; devam."));
            ResetBreaks(now, p);
            return false;
        }
        bool busy = hit || view.State.HasTarget || _attackHeld || _pull != PullState.Off || _lastItem != null
                    || Phase is BotPhase.Fighting or BotPhase.Looting || MobClose(view);
        if (now < _nextBreak || busy)
            return false;
        double seconds = Math.Max(1, p.BreakSeconds) * (0.75 + 0.5 * _breakRandom.NextDouble());
        _breakUntil = now + TimeSpan.FromSeconds(seconds);
        Release(actions, p);
        Enter(BotPhase.Searching, now);
        actions.Add(new NoteAction($"☕ Kısa mola ({seconds:0} sn)."));
        return true;
    }
}
