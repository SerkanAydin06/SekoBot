using SekoBot.Config;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// The players whose sight ends the farm for a while (the user, 2026-12-23): the farm logs out of the game, waits and
/// comes back. The names are the user's own list in the data folder, going round through the shared pool.
/// </summary>
internal static class BlackList
{
    public const string FileName = "kara-liste.json";
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(10);
    private static readonly object Gate = new();
    private static HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);
    private static DateTime _lookedAt;

    private static HashSet<string> Names()
    {
        lock (Gate)
        {
            if (DateTime.UtcNow - _lookedAt >= LookEvery)
            {
                _lookedAt = DateTime.UtcNow;
                if (OwnCharacters.Read(Path.Combine(ProfileStore.Directory, FileName)) is { } names)
                    _names = new(names.Select(n => n.Trim()).Where(n => n.Length > 0), StringComparer.OrdinalIgnoreCase);
            }
            return _names;
        }
    }

    private static string FilePath => Path.Combine(ProfileStore.Directory, FileName);

    public static bool Has(string name) => Names().Contains(name.Trim());

    /// <summary>Put on the list, or taken off it, by the user ("Oyuncular").</summary>
    public static void Set(string name, bool listed)
    {
        SharedFile.Update<List<string>>(FilePath, list =>
        {
            list.RemoveAll(n => string.Equals(n.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (listed)
                list.Add(name.Trim());
        });
        lock (Gate)
            _lookedAt = default;
    }

    /// <summary>The first listed player in sight, or null.</summary>
    public static OtherPlayer? Seen(IReadOnlyList<OtherPlayer>? players) => SeenOf(players, Names());

    internal static OtherPlayer? SeenOf(IReadOnlyList<OtherPlayer>? players, IReadOnlySet<string> names) =>
        names.Count == 0 ? null : players?.FirstOrDefault(p => p.Name.Length > 0 && names.Contains(p.Name.Trim()));
}
