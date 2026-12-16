using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SekoBot.Config;

namespace SekoBot.Pool;

/// <summary>
/// The general settings everyone in the pool plays by (the user 2026-12-14: "tam ortak": whoever changes one changes it
/// for all): what is kept / sold / thrown away and what items are worth, the targets, buying potions and selling, the
/// market list, breaks and safety. How a character fights (skills, potions' levels, how many mobs, keys, its farm area)
/// stays its own. Kept in <see cref="PoolFiles.SettingsFile"/> while the pool is on.
/// </summary>
internal static class SharedSettings
{
    internal static readonly string[] Names =
    [
        // Items: what is picked up, kept, sold, thrown away.
        nameof(BotProfile.VisionCleanBag), nameof(BotProfile.VisionKeepMaterials), nameof(BotProfile.VisionKeepMinValue),
        nameof(BotProfile.VisionCleanAtFree), nameof(BotProfile.VisionKeepNames), nameof(BotProfile.VisionThrowNames),
        nameof(BotProfile.VisionStayNames), nameof(BotProfile.VisionOtherItems), nameof(BotProfile.VisionStayItems),
        nameof(BotProfile.VisionSellItems), nameof(BotProfile.VisionThrowItems), nameof(BotProfile.VisionGrabImportant),
        nameof(BotProfile.VisionImportantValue), nameof(BotProfile.VisionSkipThrown), nameof(BotProfile.VisionThrowOutside),
        nameof(BotProfile.LootBonuses), nameof(BotProfile.LootBonusMaxLevel), nameof(BotProfile.EventLoot),
        // Targets.
        nameof(BotProfile.Metins), nameof(BotProfile.OnlyMobs), nameof(BotProfile.SkipMobs),
        // Selling and buying potions.
        nameof(BotProfile.SellToNpc), nameof(BotProfile.BuyPotions), nameof(BotProfile.BuyPotionsBelow),
        nameof(BotProfile.BuyPotionsUpTo), nameof(BotProfile.KeepYang),
        // Market.
        nameof(BotProfile.MarketWanted), nameof(BotProfile.MarketDeals), nameof(BotProfile.MarketDealPercent),
        // Breaks and safety.
        nameof(BotProfile.Breaks), nameof(BotProfile.BreakEveryMin), nameof(BotProfile.BreakSeconds),
        nameof(BotProfile.StopNearGm), nameof(BotProfile.PvpGuard), nameof(BotProfile.CrowdGuard),
    ];

    private static readonly object Gate = new();
    private static string? _applied;

    /// <summary>On once this computer has been with the pool (before, the pool's settings would be overwritten by its own).</summary>
    public static volatile bool On;

    public static string FilePath => Path.Combine(ProfileStore.Directory, PoolFiles.SettingsFile);

    internal static string ToJson(BotProfile profile)
    {
        var all = JsonSerializer.SerializeToNode(profile, ProfileStore.JsonOptions)!.AsObject();
        var shared = new JsonObject();
        foreach (string name in Names)
            shared[name] = all[name]?.DeepClone();
        return shared.ToJsonString(ProfileStore.JsonOptions);
    }

    /// <summary>The settings saved: written to the shared file (when it isn't waiting to be applied: a newer one came).</summary>
    public static void Keep(BotProfile profile) => Keep(profile, FilePath, On);

    internal static void Keep(BotProfile profile, string path, bool on)
    {
        if (!on)
            return;
        lock (Gate)
        {
            try
            {
                string? now = File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
                if (now != null && now != _applied)
                    return; // settings came (from the pool, another PARDUS) that aren't put in yet
                string json = ToJson(profile);
                if (now != null && JsonNode.DeepEquals(JsonNode.Parse(now), JsonNode.Parse(json)))
                {
                    _applied = now;
                    return;
                }
                Trouble.WriteSafely(path, json);
                _applied = json;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        }
    }

    /// <summary>The shared settings put into the profile. True when one of them changed.</summary>
    public static bool Apply(BotProfile profile, string? path = null)
    {
        path ??= FilePath;
        lock (Gate)
        {
            try
            {
                if (!File.Exists(path))
                    return false;
                string text = File.ReadAllText(path, Encoding.UTF8);
                if (JsonNode.Parse(text) is not JsonObject shared)
                    return false;
                string before = ToJson(profile);
                foreach (string name in Names)
                {
                    if (!shared.TryGetPropertyValue(name, out var value) || value == null || typeof(BotProfile).GetProperty(name) is not { } property)
                        continue;
                    try
                    {
                        if (value.Deserialize(property.PropertyType, ProfileStore.JsonOptions) is { } read)
                            property.SetValue(profile, read);
                    }
                    catch (JsonException) { }
                }
                ProfileStore.Normalize(profile);
                _applied = text;
                return !JsonNode.DeepEquals(JsonNode.Parse(before), JsonNode.Parse(ToJson(profile)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return false; }
        }
    }

    /// <summary>The shared file holds what isn't in this PARDUS's settings yet (the pool brought it, or another PARDUS wrote it).</summary>
    public static bool Waiting() => Waiting(FilePath, On);

    internal static bool Waiting(string path, bool on)
    {
        if (!on)
            return false;
        lock (Gate)
        {
            try { return File.Exists(path) && File.ReadAllText(path, Encoding.UTF8) != _applied; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    /// <summary>For the tests: forgets what was applied.</summary>
    internal static void Reset() { lock (Gate) _applied = null; }
}
