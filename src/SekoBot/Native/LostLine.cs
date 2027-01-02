namespace SekoBot.Native;

/// <summary>
/// The game lost its server without going to its login screen (SekoLast, 2027-01-02 00:47: the line fell, the world stood
/// still in memory and the bot "walked to a mob" in it for a quarter of an hour, no kill, no log line). Told by the game's
/// process holding no connection to a server while the character's experience stands still too.
/// </summary>
internal sealed class LostLine
{
    /// <summary>How its log line begins ("Analiz" → Ping counts it as thrown out of the game).</summary>
    internal const string Told = "🔌 Oyunun sunucu bağlantısı kopmuş";
    /// <summary>Gone this long: a change of map or channel connects anew within seconds.</summary>
    internal static readonly TimeSpan After = TimeSpan.FromSeconds(90);
    /// <summary>Gone this long when the game draws nothing either: no change of map or channel, those go on drawing (2027-01-02
    /// 08:49 and 12:18: frozen, never came back, opened anew only three and a half minutes later).</summary>
    internal static readonly TimeSpan AfterStill = TimeSpan.FromSeconds(20);
    /// <summary>No connection ever seen for this game (PARDUS just started, or it can't be read on this computer): only after
    /// this long without any experience.</summary>
    internal static readonly TimeSpan AfterUnseen = TimeSpan.FromMinutes(10);
    /// <summary>Not told again sooner: where the connection can't be read, the game isn't opened anew over and over.</summary>
    internal static readonly TimeSpan Again = TimeSpan.FromMinutes(60);

    private uint _pid;
    private bool _seen;
    private DateTime _since = DateTime.MinValue, _notBefore = DateTime.MinValue;
    private long? _exp;

    /// <param name="playing">The bot works, its character in the world.</param>
    /// <param name="server">The game's server ("" none).</param>
    /// <param name="online">The internet answered just now: without it a game opened anew couldn't get in either.</param>
    /// <param name="still">The game has drawn nothing for a minute or more.</param>
    /// <returns>For how long the line has been gone, when it is time to open the game anew.</returns>
    public TimeSpan? Tick(DateTime now, uint pid, bool playing, string server, long? exp, bool online, bool still = false)
    {
        if (pid != _pid)
            (_pid, _seen, _since) = (pid, false, DateTime.MinValue);
        if (server.Length > 0)
            _seen = true;
        if (!playing || server.Length > 0 || exp != _exp || _since == DateTime.MinValue)
        {
            _exp = exp;
            _since = playing && server.Length == 0 ? now : DateTime.MinValue;
            return null;
        }
        if (!online || now < _notBefore || now - _since < (!_seen ? AfterUnseen : still ? AfterStill : After))
            return null;
        _notBefore = now + Again;
        return now - _since;
    }
}
