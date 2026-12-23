using SekoBot.Bot;
using SekoBot.Capture;

namespace SekoBot.UI;

/// <summary>A piece of a video on its way to the computer.</summary>
internal sealed record VideoPiece(string File, long At, byte[] Data, bool Last);

/// <summary>
/// The machines' videos into the computer's one folder, a piece at a time over the same line as the logs. A video leaves the
/// machine only once the computer has all of it.
/// </summary>
internal static class VideoPost
{
    internal const int PieceBytes = 1024 * 1024;
    /// <summary>One video never grows over this on the computer.</summary>
    private const long LongestFile = 200L * 1024 * 1024;
    private static string? _file;
    private static long _at;

    /// <summary>The next piece of the oldest whole video; null: none waits.</summary>
    internal static VideoPiece? Next(string folder)
    {
        if (_file == null || !File.Exists(_file))
        {
            _file = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.mp4").Order(StringComparer.Ordinal).FirstOrDefault() : null;
            _at = 0;
            if (_file == null)
                return null;
        }
        using var from = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.Read);
        from.Position = Math.Min(_at, from.Length);
        var data = new byte[(int)Math.Min(PieceBytes, from.Length - from.Position)];
        from.ReadExactly(data);
        return new(Path.GetFileName(_file), _at, data, _at + data.Length >= from.Length);
    }

    /// <summary>The computer has written the piece: the next one, or the video gone from here.</summary>
    internal static void Taken(VideoPiece piece)
    {
        _at += piece.Data.Length;
        if (!piece.Last || _file == null)
            return;
        File.Delete(_file);
        _file = null;
    }

    /// <summary>The line broke: the video from its start again.</summary>
    internal static void Again() => (_file, _at) = (null, 0);

    /// <summary>On the computer: the piece written. False: not taken (not a video's name, pieces out of order).</summary>
    internal static bool Save(string folder, VideoPiece piece)
    {
        string name = AllLogs.SafeName(piece.File ?? "");
        if (name.Length is 0 or > 150 || !name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) || piece.Data == null || piece.At < 0 || piece.At + piece.Data.Length > LongestFile)
            return false;
        Directory.CreateDirectory(folder);
        string whole = Path.Combine(folder, name), part = whole + VideoFile.PartEnd;
        using (var to = new FileStream(part, piece.At == 0 ? FileMode.Create : FileMode.OpenOrCreate, FileAccess.Write))
        {
            if (to.Length != piece.At)
                return false;
            to.Position = piece.At;
            to.Write(piece.Data);
        }
        if (piece.Last)
        {
            File.Move(part, whole, overwrite: true);
            PlayerVideos.Trim(folder, PlayerVideos.MostBytes);
        }
        return true;
    }
}
