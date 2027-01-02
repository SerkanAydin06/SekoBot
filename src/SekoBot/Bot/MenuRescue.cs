namespace SekoBot.Bot;

/// <summary>When a game window standing in its Alt menu is freed: not at once (the user may have opened it), then again
/// until it is out; told once each time.</summary>
internal sealed class MenuRescue
{
    internal static readonly TimeSpan After = TimeSpan.FromSeconds(10), Every = TimeSpan.FromSeconds(2);
    private TimeSpan? _since;
    private bool _told;

    /// <returns>Whether the menu is to be closed now, and whether that is to be told.</returns>
    public (bool End, bool Tell) Tick(TimeSpan now, bool inMenu)
    {
        if (!inMenu)
        {
            (_since, _told) = (null, false);
            return (false, false);
        }
        _since ??= now;
        if (now - _since < After)
            return (false, false);
        bool tell = !_told;
        _told = true;
        return (true, tell);
    }
}
