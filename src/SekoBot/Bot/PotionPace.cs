namespace SekoBot.Bot;

/// <summary>
/// How long the potions in the bag last at the pace they are drunk, to say so while there is still time to buy some (a
/// bot that buys none itself stops when they run out). Pure logic.
/// </summary>
internal sealed class PotionPace
{
    public static readonly TimeSpan WarnAt = TimeSpan.FromMinutes(30);
    /// <summary>The pace is taken over this long, and not told from less than <see cref="Least"/>.</summary>
    internal static readonly TimeSpan Window = TimeSpan.FromMinutes(20), Least = TimeSpan.FromMinutes(8);
    /// <summary>More gone at once than this: sold, moved or not read, not drunk.</summary>
    internal const int AtOnce = 5;
    /// <summary>This many more than at the warning: bought, the next running out is told again.</summary>
    internal const int Refill = 50;

    private readonly Queue<(TimeSpan At, int Count)> _drunk = [];
    private TimeSpan? _since;
    private int? _last, _warnedAt;

    /// <summary>One look at the count; how long it lasts when that is to be told now.</summary>
    public TimeSpan? Update(TimeSpan now, int left)
    {
        if (_last is not { } last || last - left > AtOnce)
        {
            _drunk.Clear();
            _since = now;
        }
        else if (left < last)
            _drunk.Enqueue((now, last - left));
        _last = left;
        if (_warnedAt is { } warned && left >= warned + Refill)
            _warnedAt = null;
        while (_drunk.Count > 0 && now - _drunk.Peek().At > Window)
            _drunk.Dequeue();
        var over = now - _since!.Value;
        if (over > Window)
            over = Window;
        int count = _drunk.Sum(d => d.Count);
        if (_warnedAt != null || left <= 0 || over < Least || count < 5)
            return null;
        var lasts = over * ((double)left / count);
        if (lasts > WarnAt)
            return null;
        _warnedAt = left;
        return lasts;
    }

    /// <summary>A new start: the time stopped isn't counted.</summary>
    public void Reset()
    {
        _drunk.Clear();
        _since = null;
        _last = null;
    }
}
