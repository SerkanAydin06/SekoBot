namespace SekoBot.Bot;

/// <summary>A game that has stopped drawing told while it lasts: <see cref="FreezeMeter"/> tells it with the next picture, and
/// when none comes nothing was told until a quarter of an hour without a kill (2027-01-02 04:28).</summary>
internal sealed class StillGame
{
    internal const int TellMs = 60_000;
    private bool _told;

    /// <returns>Whether to tell it now: once each time.</returns>
    public bool Tick(double stillMs, bool working)
    {
        if (stillMs < TellMs)
            _told = false;
        if (stillMs < TellMs || !working || _told)
            return false;
        return _told = true;
    }
}
