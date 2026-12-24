using System.Text.Json;
using SekoBot.Config;

namespace SekoBot.Bot;

/// <summary>
/// The private messages already seen, kept on disk: the game brings old ones up again (2026-12-24 12:37, nine minutes after an
/// update, a message told 85 minutes before), and a PARDUS just opened knew nothing of what the one before it had told.
/// </summary>
internal sealed class ToldMessages
{
    public const string FileName = "bildirilen-mesajlar.json";
    internal const int KeepDays = 30, Most = 3000;
    /// <summary>The same words again are news after this long.</summary>
    internal static readonly TimeSpan SameFor = TimeSpan.FromHours(24);
    /// <summary>Shorter ones ("selam", "ok", "?") are really written again and again.</summary>
    internal const int ShortBelow = 8;

    private Dictionary<string, DateTime> _seen = [];
    private bool _changed;

    private static string Key(string me, string with, string text) => $"{me.Trim()}|{with.Trim()}|{text.Trim()}";

    public void Note(string me, string with, string text, DateTime now)
    {
        _seen[Key(me, with, text)] = now;
        _changed = true;
    }

    /// <summary>Whether this is an old one coming up again. <paramref name="once"/>: it can only come once ever (a level reached).</summary>
    public bool Again(string me, string with, string text, bool once, DateTime now) =>
        (once || text.Trim().Length >= ShortBelow) && _seen.TryGetValue(Key(me, with, text), out var at) && (once || now - at < SameFor);

    public void Load(string path)
    {
        try
        {
            if (File.Exists(path))
                _seen = JsonSerializer.Deserialize<Dictionary<string, DateTime>>(File.ReadAllText(path)) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { _seen = []; }
    }

    /// <summary>Written when something came since.</summary>
    public void Save(string path, DateTime now)
    {
        if (!_changed)
            return;
        _changed = false;
        _seen = _seen.Where(s => now - s.Value < TimeSpan.FromDays(KeepDays)).OrderByDescending(s => s.Value).Take(Most).ToDictionary(s => s.Key, s => s.Value);
        Trouble.WriteSafely(path, JsonSerializer.Serialize(_seen));
    }
}
