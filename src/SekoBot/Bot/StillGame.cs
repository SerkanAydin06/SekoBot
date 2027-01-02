namespace SekoBot.Bot;

/// <summary>A game that has stopped drawing told while it lasts: <see cref="FreezeMeter"/> tells it with the next picture, and
/// when none comes nothing was told until a quarter of an hour without a kill (2027-01-02 04:28).</summary>
internal sealed class StillGame
{
    internal const int TellMs = 60_000, GivenUpMs = 3_600_000;
    private bool _told;

    /// <summary>Whether this time counts for the account's turn: not while the game stands (44 minutes of BigBoshy's three hours
    /// were lost so), but after an hour again: then the change to the next account may be what gets it going.</summary>
    internal static bool Plays(double stillMs) => stillMs is < TellMs or >= GivenUpMs;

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
