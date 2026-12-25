using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SekoBot.Pool;

/// <summary>
/// The pool's JSON files changed on two computers since they were last alike (the base): both changes kept.
/// Objects key by key, lists as sets (what one side added comes in, what one side took out goes), a value changed on
/// both sides: this computer's. Counters (the heat map) add up both sides' growth.
/// </summary>
internal static class PoolMerge
{
    private static readonly JsonSerializerOptions Out = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>The two files merged; null when one of them isn't JSON (then the caller keeps this computer's).</summary>
    /// <param name="baseText">The file as both last had it; null when they never had it alike (first join): a union.</param>
    /// <param name="addNumbers">Numbers changed on both sides are counters: local + remote − base.</param>
    public static byte[]? Merge(byte[]? baseText, byte[] local, byte[] remote, bool addNumbers = false)
    {
        var l = Parse(local);
        var r = Parse(remote);
        if (l == null || r == null)
            return null;
        var b = baseText == null ? null : Parse(baseText);
        var merged = Node(b, l, r, addNumbers);
        return Encoding.UTF8.GetBytes(merged?.ToJsonString(Out) ?? "null");
    }

    /// <summary>
    /// A settings file (a profile): setting by setting, never inside one (a skill's time list or its keys are one setting:
    /// made a union, "60, 60, 0, 0, 0" would lose its zeros). Changed on one side: that side's; on both: this computer's;
    /// no common base (joining): the pool's.
    /// </summary>
    public static byte[]? MergeSettings(byte[]? baseText, byte[] local, byte[] remote)
    {
        if (Parse(local) is not JsonObject l || Parse(remote) is not JsonObject r)
            return null;
        var b = baseText == null ? null : Parse(baseText) as JsonObject;
        var result = new JsonObject();
        foreach (string key in l.Select(p => p.Key).Concat(r.Select(p => p.Key).Where(k => !l.ContainsKey(k))))
        {
            bool inL = l.TryGetPropertyValue(key, out var lv), inR = r.TryGetPropertyValue(key, out var rv);
            JsonNode? take = !inR ? lv : !inL ? rv
                : b == null ? rv
                : b.TryGetPropertyValue(key, out var bv) && Same(bv, lv) ? rv : lv;
            result[key] = take?.DeepClone();
            if (key == nameof(Config.BotProfile.MarketWanted) && inL && inR)
                BoughtTogether(b?[key] as JsonArray, lv as JsonArray, rv as JsonArray, result[key] as JsonArray);
        }
        return Encoding.UTF8.GetBytes(result.ToJsonString(Out));
    }

    /// <summary>
    /// How many of a wanted item were bought is a count, whoever's list wins: a computer off for days came with 25 and the
    /// 179 bought meanwhile were forgotten (2026-12-24), so the limit would have been passed. Both sides' growth added.
    /// </summary>
    private static void BoughtTogether(JsonArray? b, JsonArray? l, JsonArray? r, JsonArray? into)
    {
        foreach (var want in into?.OfType<JsonObject>() ?? [])
        {
            if (Of(l, want) is not int mine || Of(r, want) is not int theirs)
                continue;
            int had = Of(b, want) ?? 0;
            // Set to 0 on one side: begun anew there.
            want["Bought"] = had > 0 && (mine == 0 || theirs == 0) ? 0
                : b != null && mine >= had && theirs >= had ? mine + theirs - had : Math.Max(mine, theirs);
        }

        static int? Of(JsonArray? list, JsonObject want) =>
            list?.OfType<JsonObject>().FirstOrDefault(w => Same(w["Name"], want["Name"]) && Same(w["Bonuses"], want["Bonuses"])) is { } same
                ? same["Bought"] is JsonValue v && Number(v) is { } n ? (int)n : 0 : null;
    }

    internal static JsonNode? Parse(byte[] text)
    {
        try
        {
            var span = text.AsSpan();
            if (span.Length >= 3 && span[0] == 0xEF && span[1] == 0xBB && span[2] == 0xBF)
                span = span[3..];
            return JsonNode.Parse(span, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true });
        }
        catch (JsonException) { return null; }
    }

    private static bool Same(JsonNode? a, JsonNode? b) => JsonNode.DeepEquals(a, b);

    private static JsonNode? Node(JsonNode? b, JsonNode? l, JsonNode? r, bool add)
    {
        if (Same(l, r))
            return l?.DeepClone();
        if (b != null && Same(b, l))
            return r?.DeepClone();
        if (b != null && Same(b, r))
            return l?.DeepClone();
        if (l is JsonObject lo && r is JsonObject ro)
            return Object(b as JsonObject, lo, ro, add);
        if (l is JsonArray la && r is JsonArray ra)
            return Array(b as JsonArray, la, ra);
        if (add && l is JsonValue lv && r is JsonValue rv && Number(lv) is { } ln && Number(rv) is { } rn)
        {
            double bn = b is JsonValue bv && Number(bv) is { } n ? n : 0;
            double sum = ln + rn - bn;
            bool whole = IsWhole(lv) && IsWhole(rv) && (b == null || b is JsonValue bw && IsWhole(bw));
            return whole ? JsonValue.Create((long)Math.Round(sum)) : JsonValue.Create(Math.Round(sum, 6));
        }
        return l?.DeepClone(); // changed on both sides: this computer's
    }

    private static double? Number(JsonValue v) =>
        v.GetValueKind() == JsonValueKind.Number && v.TryGetValue(out double d) ? d : null;

    private static bool IsWhole(JsonValue v) => v.GetValueKind() == JsonValueKind.Number && v.TryGetValue(out long _);

    private static JsonObject Object(JsonObject? b, JsonObject l, JsonObject r, bool add)
    {
        var result = new JsonObject();
        var keys = l.Select(p => p.Key).Concat(r.Select(p => p.Key).Where(k => !l.ContainsKey(k)));
        foreach (string key in keys)
        {
            bool inL = l.TryGetPropertyValue(key, out var lv), inR = r.TryGetPropertyValue(key, out var rv);
            bool inB = b != null && b.TryGetPropertyValue(key, out _);
            JsonNode? bv = inB ? b![key] : null;
            if (inL && inR)
                result[key] = Node(inB ? bv : null, lv, rv, add);
            else if (inL)
            {
                // Not on the other side: taken out there (kept only when changed here since) or added here.
                if (!inB || !Same(bv, lv))
                    result[key] = lv?.DeepClone();
            }
            else if (!inB || !Same(bv, rv))
                result[key] = rv?.DeepClone();
        }
        return result;
    }

    private static JsonArray Array(JsonArray? b, JsonArray l, JsonArray r)
    {
        static string Key(JsonNode? n) => n?.ToJsonString() ?? "null";
        var inBase = b == null ? [] : b.Select(Key).ToHashSet();
        var inRemote = r.Select(Key).ToHashSet();
        var result = new JsonArray();
        var seen = new HashSet<string>();
        foreach (var item in l)
        {
            string key = Key(item);
            // Taken out on the other side (it had it in the base, has it no more).
            if (b != null && inBase.Contains(key) && !inRemote.Contains(key))
                continue;
            if (seen.Add(key))
                result.Add(item?.DeepClone());
        }
        var inLocal = l.Select(Key).ToHashSet();
        foreach (var item in r)
        {
            string key = Key(item);
            // Taken out here: not brought back.
            if (b != null && inBase.Contains(key) && !inLocal.Contains(key))
                continue;
            if (seen.Add(key))
                result.Add(item?.DeepClone());
        }
        return result;
    }
}
