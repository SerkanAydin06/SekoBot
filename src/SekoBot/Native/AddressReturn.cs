namespace SekoBot.Native;

/// <summary>
/// After the game was closed for a changed internet address: the old address waited for (the user: "o eski ip tekrar
/// gelince yeniden oyuna bağlansın"). Ready once the address read is the old one and has stayed so for
/// <see cref="Steady"/> (an address going back and forth doesn't open and close the game again and again).
/// </summary>
internal sealed class AddressReturn(string closedOn, TimeSpan steady)
{
    public string ClosedOn { get; } = closedOn;
    public TimeSpan Steady { get; } = steady;

    /// <summary>When the old address was first seen again (MinValue: not back).</summary>
    public DateTime BackSince { get; private set; } = DateTime.MinValue;

    /// <summary>The address read now ("" not known: no change): true when back and steady long enough.</summary>
    public bool Seen(string address, DateTime now)
    {
        if (address.Length == 0)
            return BackSince != DateTime.MinValue && now - BackSince >= Steady;
        if (address != ClosedOn)
        {
            BackSince = DateTime.MinValue;
            return false;
        }
        if (BackSince == DateTime.MinValue)
            BackSince = now;
        return now - BackSince >= Steady;
    }
}
