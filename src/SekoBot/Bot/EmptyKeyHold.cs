namespace SekoBot.Bot;

/// <summary>
/// How long the bot stands waiting for an empty HP potion key to be filled before it goes on fighting. Not for the blink
/// in which the game moves the key on to the next stack, and never for long: when the filling can't start (another bot
/// keeps the screen), fighting on is what the bot did before. Given up once, it waits again only after
/// <see cref="Reset"/> or once the key was seen filled.
/// </summary>
internal sealed class EmptyKeyHold
{
    internal static readonly TimeSpan Blink = TimeSpan.FromMilliseconds(500), Longest = TimeSpan.FromSeconds(20);

    private TimeSpan? _from;
    public bool Holding { get; private set; }

    /// <param name="emptySince">Since when the key reads empty (null: it holds something).</param>
    /// <param name="fillable">The bag has a potion for it and a try may start soon.</param>
    public bool Tick(TimeSpan now, TimeSpan? emptySince, bool fillable)
    {
        if (emptySince is not { } since)
            Reset();
        else if (!fillable || now - since < Blink)
            Holding = false;
        else
        {
            _from ??= now;
            Holding = now - _from.Value < Longest;
        }
        return Holding;
    }

    public void Reset()
    {
        _from = null;
        Holding = false;
    }
}
