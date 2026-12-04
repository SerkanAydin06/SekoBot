namespace SekoBot.Bot;

/// <summary>What to do about a tick that failed.</summary>
/// <param name="Log">The line for the log (null: nothing new to say).</param>
/// <param name="Detail">The whole error (where it happened) to the log file: the first time this error is seen.</param>
/// <param name="GiveUp">Ticks have failed without a break for <see cref="TickFaults.GiveUpAfter"/>: the bot is blind and
/// is to be stopped (said once, until a tick works again).</param>
internal readonly record struct TickFault(string? Log, bool Detail, bool GiveUp);

/// <summary>
/// Errors of the bot's tick (reading the game, deciding what to do). One that comes and goes is logged and the bot goes
/// on. One that stays used to be written on every tick (many lines a second, never where it happened) while the bot kept
/// acting on a state it could not read; now it is told once, summed up once a minute, and after half a minute without a
/// single good tick the bot is stopped.
/// </summary>
internal sealed class TickFaults
{
    /// <summary>Failing without a break this long: the bot is stopped.</summary>
    internal static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(30);
    /// <summary>The same error still coming: summed up this often.</summary>
    internal static readonly TimeSpan RepeatEvery = TimeSpan.FromMinutes(1);

    private TimeSpan? _failingSince;
    private TimeSpan _toldAt;
    private string? _lastKind;
    private int _sinceTold, _inRow;
    private bool _gaveUp;

    /// <summary>Ticks failing now (none good since the first failure).</summary>
    public bool Failing => _failingSince != null;

    /// <summary>The same error: of the same type, from the same place, with the same message.</summary>
    internal static string KindOf(Exception ex) => $"{ex.GetType().FullName}|{ex.TargetSite?.DeclaringType?.Name}.{ex.TargetSite?.Name}|{ex.Message}";

    public TickFault Failed(Exception ex, TimeSpan now)
    {
        _failingSince ??= now;
        _inRow++;
        string kind = KindOf(ex);
        string? log = null;
        bool detail = false;
        if (kind != _lastKind)
        {
            _lastKind = kind;
            _toldAt = now;
            _sinceTold = 0;
            log = $"Analiz hatası: {ex.Message}";
            detail = true;
        }
        else
        {
            _sinceTold++;
            if (now - _toldAt >= RepeatEvery)
            {
                log = $"Analiz hatası sürüyor (son {(int)(now - _toldAt).TotalSeconds} sn'de {_sinceTold} kez): {ex.Message}";
                _toldAt = now;
                _sinceTold = 0;
            }
        }
        bool giveUp = !_gaveUp && now - _failingSince.Value >= GiveUpAfter;
        if (giveUp)
            _gaveUp = true;
        return new TickFault(log, detail, giveUp);
    }

    /// <summary>A tick that worked: the failures behind are over.</summary>
    /// <returns>The line for the log when a run of failures has just ended (null otherwise).</returns>
    public string? Succeeded(TimeSpan now)
    {
        if (_failingSince is not { } since)
            return null;
        string? log = _inRow > 1 ? $"Analiz yeniden çalışıyor ({_inRow} hatalı turdan sonra, {(int)(now - since).TotalSeconds} sn)." : null;
        _failingSince = null;
        _lastKind = null;
        _inRow = _sinceTold = 0;
        _gaveUp = false;
        return log;
    }
}
