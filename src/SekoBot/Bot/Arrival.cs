namespace SekoBot.Bot;

/// <summary>
/// Coming into the game to go on with a character's work: when to begin, and when somebody else came in. The name read right after
/// the login can still be that of the character before (2027-01-01, the first change of accounts: "BigBoshy" read for some seconds
/// after Germenyum had come in, the work given up and the windows left as they were), so another name only counts when it stays.
/// </summary>
internal sealed class Arrival
{
    internal enum Seen { Wait, Ready, Other }

    /// <summary>In the game this long with the right character (loaded, the screens settled) before the work starts.</summary>
    internal static readonly TimeSpan Settle = TimeSpan.FromSeconds(8);
    /// <summary>Another name read this long is another character.</summary>
    internal static readonly TimeSpan OldNameFor = TimeSpan.FromSeconds(20);

    private DateTime? _right, _other;

    /// <summary>Not in the game, or the work begun.</summary>
    public void Reset() => _right = _other = null;

    /// <param name="meant">The character whose work it is; empty: whoever comes in.</param>
    /// <param name="read">The name read in the game; empty: not read.</param>
    public Seen Look(string meant, string read, DateTime now)
    {
        if (meant.Length > 0 && read.Length > 0 && !read.Equals(meant, StringComparison.Ordinal))
        {
            _right = null;
            return now - (_other ??= now) < OldNameFor ? Seen.Wait : Seen.Other;
        }
        _other = null;
        return now - (_right ??= now) < Settle ? Seen.Wait : Seen.Ready;
    }
}
