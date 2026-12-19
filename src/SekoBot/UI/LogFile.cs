using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>
/// The log also goes to %LOCALAPPDATA%\SekoBot\gunluk.txt (with the date), so what happened can be
/// looked at later. Over 2 MB the file is moved to gunluk-eski.txt (see Turn) and a new one is started.
/// Writing problems are ignored (the log window still shows everything).
/// </summary>
internal static class LogFile
{
    private const long MaxBytes = 2 * 1024 * 1024;
    private static readonly object Gate = new();

    public static string FilePath => Path.Combine(ProfileStore.Directory, Instance.FileName("gunluk", "txt"));

    public static void Append(string line)
    {
        string dated = $"{DateTime.Now:yyyy-MM-dd} {line}";
        AllLogs.Line(dated);
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(ProfileStore.Directory);
                var file = new FileInfo(FilePath);
                if (file.Exists && file.Length > MaxBytes)
                    Turn(FilePath, Path.Combine(ProfileStore.Directory, Instance.FileName("gunluk-eski", "txt")));
                File.AppendAllText(FilePath, dated);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Moves the full log to the old one. When the old one can't be replaced (another program has it open), to a second
    /// old name; when that can't be done either, the log just grows and it is tried again with the next line. A failed
    /// move must not stop the writing (2026-12-10: a program reading gunluk-eski.txt stopped the log for 45 minutes).
    /// </summary>
    internal static void Turn(string path, string old)
    {
        foreach (string to in new[] { old, Path.ChangeExtension(old, null) + "-2" + Path.GetExtension(old) })
        {
            try
            {
                File.Move(path, to, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
