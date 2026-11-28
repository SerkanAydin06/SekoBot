namespace SekoBot.Bot;

/// <summary>
/// The maps by the names the game gives them ("Pyungmoo Bölgesi" in its texts) instead of their codes (c2): the
/// game keeps no "code → name" table the bot could read (searched 2026-11-28), so they are written here. The first
/// villages as the user named them: Yongan (red), Joan (yellow), Pyungmoo (blue); the second ones from the game's texts.
/// </summary>
internal static class MapNames
{
    private static readonly Dictionary<string, (string Name, string Kingdom)> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["a2"] = ("Yongan", "Kırmızı"),
        ["b2"] = ("Joan", "Sarı"),
        ["c2"] = ("Pyungmoo", "Mavi"),
        ["a3"] = ("Yayang", "Kırmızı"),
        ["b3"] = ("Bokjung", "Sarı"),
        ["c3"] = ("Bakra", "Mavi"),
        ["shop"] = ("Pazar", ""),
    };

    /// <summary>"Pyungmoo" for c2; the code itself when not known.</summary>
    public static string Name(string code) => Known.TryGetValue(code, out var map) ? map.Name : code;

    /// <summary>"Mavi" (the kingdom's colour) for c2; "" when not known or no kingdom's.</summary>
    public static string Kingdom(string code) => Known.TryGetValue(code, out var map) ? map.Kingdom : "";

    /// <summary>"Pyungmoo (Mavi)" — the code is only shown for a map not known by name.</summary>
    public static string Full(string code) => Known.TryGetValue(code, out var map)
        ? map.Kingdom.Length > 0 ? $"{map.Name} ({map.Kingdom})" : map.Name : code;
}
