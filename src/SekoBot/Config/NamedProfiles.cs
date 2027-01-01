using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SekoBot.Config;

/// <summary>
/// Settings saved under a name ("Profil1"), the same for every character and every computer that picks it (the user,
/// 2026-12-18: "her karakter için ayrı ayar olmayacak … profil1 diye kaydettim, farklı pclerde onu seçince aynı ayarlar
/// ile oynayabilecek"): how it fights, what it picks up and sells, potions, keys, the market list, breaks, the farm
/// area. Kept in profiller/NAME.json (the shared pool carries the folder to the other computers). What belongs to this
/// computer or this PARDUS window (<see cref="Local"/>: Telegram, the input way, the window, the game's folder, the
/// page shown) stays in profile.json.
/// </summary>
internal static class NamedProfiles
{
    /// <summary>The settings that stay with this PARDUS (two computers on one Telegram bot would answer twice, …).</summary>
    internal static readonly string[] Local =
    [
        nameof(BotProfile.Version), nameof(BotProfile.ActiveProfile), nameof(BotProfile.GameWindowTitle),
        nameof(BotProfile.TelegramEnabled), nameof(BotProfile.TelegramToken), nameof(BotProfile.TelegramChatId), nameof(BotProfile.TelegramCommands), nameof(BotProfile.TelegramReport), nameof(BotProfile.TelegramWatch),
        nameof(BotProfile.SingleGame), nameof(BotProfile.SingleGameWidth), nameof(BotProfile.SingleGameHeight), nameof(BotProfile.KeepGameInFront),
        nameof(BotProfile.ScreenPlay), nameof(BotProfile.UiMode), nameof(BotProfile.AccentColor), nameof(BotProfile.MapEvents), nameof(BotProfile.MapRelief), nameof(BotProfile.MapThree), nameof(BotProfile.MapSolids),
        nameof(BotProfile.MapLearned), nameof(BotProfile.MapFarMobs), nameof(BotProfile.MiniMode), nameof(BotProfile.MarketResume),
        nameof(BotProfile.AutoStart), nameof(BotProfile.LastCharacter), nameof(BotProfile.LastGameFolder),
        nameof(BotProfile.AutoLogin), nameof(BotProfile.AutoLoginMinutes),
        nameof(BotProfile.KeepInterceptionFocus), nameof(BotProfile.InterceptionKeys), nameof(BotProfile.UsbBoardKeys),
        nameof(BotProfile.RecordFrameIntervalMs), nameof(BotProfile.RecordMaxMb), nameof(BotProfile.GoalPlayedMinutes), nameof(BotProfile.GoalSavedAt),
        nameof(BotProfile.Empire), nameof(BotProfile.MarketShout), nameof(BotProfile.MarketShoutText), nameof(BotProfile.MarketShoutSeconds),
    ];

    /// <summary>Not in a profile: this PARDUS's own settings and what each character learned (in its own file).</summary>
    internal static bool Outside(string name) => Array.IndexOf(Local, name) >= 0 || Array.IndexOf(CharacterSettings.Learned, name) >= 0;

    /// <summary>The name given to the first one, made from the settings in use.</summary>
    public const string FirstName = "Profil1";

    public static string Folder { get; set; } = Path.Combine(ProfileStore.Directory, "profiller");

    private static readonly object Gate = new();
    /// <summary>Each profile's file as this PARDUS last read or wrote it (another text there: changed elsewhere).</summary>
    private static readonly Dictionary<string, string> Applied = new(StringComparer.OrdinalIgnoreCase);

    internal static string PathOf(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        string safe = new string([.. name.Select(c => bad.Contains(c) ? '_' : c)]).Trim();
        return Path.Combine(Folder, (safe.Length > 0 ? safe : "_") + ".json");
    }

    public static bool Exists(string name) => name.Trim().Length > 0 && File.Exists(PathOf(name));

    /// <summary>The saved names, in order.</summary>
    public static List<string> All()
    {
        try
        {
            return Directory.Exists(Folder)
                ? [.. Directory.GetFiles(Folder, "*.json").Select(Path.GetFileNameWithoutExtension).OfType<string>()
                       .Order(StringComparer.CurrentCultureIgnoreCase)]
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>The profile's part of the settings, as JSON.</summary>
    internal static string ToJson(BotProfile profile)
    {
        var all = JsonSerializer.SerializeToNode(profile, ProfileStore.JsonOptions)!.AsObject();
        foreach (string name in Local.Concat(CharacterSettings.Learned))
            all.Remove(name);
        return all.ToJsonString(ProfileStore.JsonOptions);
    }

    /// <summary>A profile's settings put into these (what the file lacks stays as it is).</summary>
    internal static void Apply(string json, BotProfile profile)
    {
        if (JsonNode.Parse(json) is not JsonObject saved)
            return;
        var wanted = profile.MarketWanted;
        foreach (var (name, value) in saved)
        {
            if (Outside(name) || typeof(BotProfile).GetProperty(name) is not { CanWrite: true } property
                || property.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), true).Length > 0)
                continue;
            try
            {
                object? read = value?.Deserialize(property.PropertyType, ProfileStore.JsonOptions);
                if (read != null || name is nameof(BotProfile.FarmSpot) or nameof(BotProfile.MySpot)) // no farm spot is a setting too
                    property.SetValue(profile, read);
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException) { }
        }
        // What was bought isn't forgotten by an older list coming in (0: begun anew).
        foreach (var want in profile.MarketWanted.Where(w => w.Bought > 0))
            if (wanted.FirstOrDefault(want.SameAs) is { } had && had.Bought > want.Bought)
                want.Bought = had.Bought;
        ProfileStore.Normalize(profile);
    }

    /// <summary>The settings saved into the profile in use (not while one that came from elsewhere waits to be put in).</summary>
    public static void Keep(BotProfile profile)
    {
        string name = profile.ActiveProfile.Trim();
        if (name.Length == 0)
            return;
        lock (Gate)
        {
            try
            {
                string path = PathOf(name);
                string? now = File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
                if (now != null && now != Applied.GetValueOrDefault(name))
                    return; // changed elsewhere (another PARDUS, the pool): put in first
                string json = ToJson(profile);
                if (now != null && JsonNode.DeepEquals(JsonNode.Parse(now), JsonNode.Parse(json)))
                    return;
                Directory.CreateDirectory(Folder);
                Trouble.WriteSafely(path, json);
                Applied[name] = json;
                if (now != null)
                    SettingHistory.Record(name, now, json, Environment.MachineName, ProfileStore.Character, DateTime.UtcNow);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        }
    }

    /// <summary>The profile in use changed elsewhere and isn't in these settings yet.</summary>
    public static bool Waiting(BotProfile profile)
    {
        string name = profile.ActiveProfile.Trim();
        if (name.Length == 0)
            return false;
        lock (Gate)
        {
            try { return File.Exists(PathOf(name)) && File.ReadAllText(PathOf(name), Encoding.UTF8) != Applied.GetValueOrDefault(name); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    /// <summary>The profile in use read into the settings. True when a setting changed.</summary>
    public static bool Take(BotProfile profile) => Take(profile, out _);

    /// <param name="changes">What changed, for the log (empty: only what PARDUS counts by itself).</param>
    public static bool Take(BotProfile profile, out List<SettingChange> changes)
    {
        changes = [];
        string name = profile.ActiveProfile.Trim();
        if (name.Length == 0)
            return false;
        lock (Gate)
        {
            try
            {
                string path = PathOf(name);
                if (!File.Exists(path))
                    return false;
                string text = File.ReadAllText(path, Encoding.UTF8);
                string before = ToJson(profile);
                Apply(text, profile);
                Applied[name] = text;
                string after = ToJson(profile);
                changes = SettingHistory.Differences(before, after);
                return !JsonNode.DeepEquals(JsonNode.Parse(before), JsonNode.Parse(after));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return false; }
        }
    }

    /// <summary>Switches to a saved profile (its settings come in), or saves the settings in use under a new name.</summary>
    public static void Use(string name, BotProfile profile)
    {
        profile.ActiveProfile = name.Trim();
        if (Exists(name))
            Take(profile);
        else
            Keep(profile);
    }

    /// <summary>A profile's file taken away (not the one in use).</summary>
    public static bool Delete(string name)
    {
        try
        {
            lock (Gate)
            {
                File.Delete(PathOf(name));
                Applied.Remove(name);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// The first start with profiles: the settings in use (this PARDUS's character's) become <see cref="FirstName"/>; a
    /// PARDUS opened beside one that made it already, or a computer the pool brought it to, takes it. True when one was set.
    /// </summary>
    public static bool Begin(BotProfile profile)
    {
        if (profile.ActiveProfile.Trim().Length > 0)
        {
            if (!Exists(profile.ActiveProfile))
                Keep(profile); // its file went (deleted on another computer): made again from these settings
            else
                Take(profile);
            return false;
        }
        string name = All().FirstOrDefault(n => n.Equals(FirstName, StringComparison.OrdinalIgnoreCase)) ?? FirstName;
        Use(name, profile);
        return true;
    }

    /// <summary>For the tests: forgets what was read and written.</summary>
    internal static void Reset() { lock (Gate) Applied.Clear(); }
}
