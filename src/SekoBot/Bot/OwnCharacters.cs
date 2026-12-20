using SekoBot.Config;
using System.Text.Json;

namespace SekoBot.Bot;

/// <summary>
/// The characters played with PARDUS on any of the user's computers (their names go round through the shared pool): their
/// market shops are the user's own, so nothing there is told as found, counted as the competition's price, or bought
/// (the user, 2026-12-20: five characters, some selling while the others watch the market).
/// </summary>
internal static class OwnCharacters
{
    public const string FileName = "karakterlerim.json";
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(10);
    private static readonly object Gate = new();
    private static HashSet<string> _names = new(StringComparer.Ordinal);
    private static DateTime _lookedAt, _written;

    private static string FilePath => Path.Combine(ProfileStore.Directory, FileName);

    /// <summary>This character is played here.</summary>
    /// <returns>Whether it was new in the list.</returns>
    public static bool Add(string name) => name.Trim().Length > 0 && !Has(name) && AddTo(FilePath, name);

    internal static bool AddTo(string path, string name)
    {
        bool added = false;
        var now = SharedFile.Update<List<string>>(path, list =>
        {
            if (list.Contains(name, StringComparer.Ordinal))
                return;
            list.Add(name);
            added = true;
        });
        if (now != null)
            lock (Gate)
                _lookedAt = default; // looked at again at once
        return added;
    }

    public static bool Has(string owner)
    {
        lock (Gate)
        {
            if (DateTime.UtcNow - _lookedAt >= LookEvery)
            {
                _lookedAt = DateTime.UtcNow;
                var written = File.GetLastWriteTimeUtc(FilePath); // missing: a date long ago
                if (written != _written && Read(FilePath) is { } names)
                {
                    _names = names;
                    _written = written;
                }
            }
            return _names.Contains(owner);
        }
    }

    /// <summary>The names in the file; null when it can't be read now (what was known stays).</summary>
    internal static HashSet<string>? Read(string path)
    {
        try
        {
            return File.Exists(path)
                ? new HashSet<string>(JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path)) ?? [], StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
}
