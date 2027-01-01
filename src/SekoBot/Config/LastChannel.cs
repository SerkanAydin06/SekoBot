using System.Text.Json;

namespace SekoBot.Config;

/// <summary>
/// The channel the character was on last, on this computer: gone back to when the game is logged into again (the user,
/// 2026-12-25). Noted once it stayed the same a while; while going back to one, the one the game put us on isn't noted.
/// </summary>
internal sealed class LastChannel
{
    public const string FileName = "son-kanal.json";
    internal static readonly TimeSpan Stays = TimeSpan.FromSeconds(12), GivenUp = TimeSpan.FromMinutes(5);

    private readonly string _file;
    private int _seen;
    private DateTime _seenAt, _backSince;

    /// <summary>0: not known.</summary>
    public int Channel { get; private set; }
    /// <summary>A login was made for this channel (0: none going on).</summary>
    public int Back { get; private set; }

    public LastChannel(string? folder = null)
    {
        _file = Path.Combine(folder ?? ProfileStore.Directory, FileName);
        try { Channel = File.Exists(_file) && JsonSerializer.Deserialize<int>(File.ReadAllText(_file)) is > 0 and < 100 and var n ? n : 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
    }

    /// <summary>Logging in: back to the last one.</summary>
    public void GoBack()
    {
        Back = Channel;
        _backSince = default;
        _seen = 0;
    }

    /// <summary>
    /// Every look in the game. The channel to change to inside the game (the bot at work, on another one than meant); 0: nothing to do.
    /// </summary>
    public int InGame(int channel, bool farming, bool otherWork, DateTime now)
    {
        if (channel is not (> 0 and < 100))
            return 0;
        if (Back > 0)
        {
            if (_backSince == default)
                _backSince = now;
            if (channel != Back && farming)
            {
                int to = Back;
                Back = 0;
                (_seen, _seenAt) = (0, now + TimeSpan.FromMinutes(1));
                return to;
            }
            if (channel != Back && !otherWork && now - _backSince < GivenUp)
                return 0;
            Back = 0;
        }
        if (now < _seenAt && _seen == 0)
            return 0; // changing over
        if (_seen != channel)
            (_seen, _seenAt) = (channel, now);
        else if (Channel != channel && now - _seenAt >= Stays)
        {
            Channel = channel;
            Trouble.WriteSafely(_file, JsonSerializer.Serialize(channel));
        }
        return 0;
    }
}
