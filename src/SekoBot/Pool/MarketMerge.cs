using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SekoBot.Pool;

/// <summary>
/// The memory mode's market files brought together when two computers read the market (the user, 2026-12-18: "pazar
/// açtım tüm bilgiler ortak olarak toplanacak"): a shop read on both sides is kept as read last; one read on one side
/// only is added; one the other side took out (gone from the market) stays out unless read again. The price history:
/// every day of every item from both sides (a day on both: this computer's).
/// </summary>
internal static class MarketMerge
{
    private static readonly JsonSerializerOptions Out = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static byte[]? Merge(byte[]? baseText, byte[] local, byte[] remote)
    {
        if (PoolMerge.Parse(local) is not JsonObject l || PoolMerge.Parse(remote) is not JsonObject r)
            return null;
        var b = baseText == null ? null : PoolMerge.Parse(baseText) as JsonObject;
        JsonObject result = l.ContainsKey("shops") ? Shops(b, l, r) : History(l, r);
        return Encoding.UTF8.GetBytes(result.ToJsonString(Out));
    }

    private static Dictionary<long, JsonObject> ById(JsonObject? book)
    {
        var all = new Dictionary<long, JsonObject>();
        if (book?["shops"] is JsonArray shops)
            foreach (var shop in shops.OfType<JsonObject>())
                if (shop["id"] is JsonValue v && v.TryGetValue(out long id))
                    all[id] = shop;
        return all;
    }

    private static DateTimeOffset Seen(JsonObject? shop) =>
        shop?["seen"] is JsonValue v && v.TryGetValue(out string? text) && DateTimeOffset.TryParse(text, out var at) ? at : DateTimeOffset.MinValue;

    private static JsonObject Shops(JsonObject? b, JsonObject l, JsonObject r)
    {
        var bases = ById(b);
        var mine = ById(l);
        var theirs = ById(r);
        var kept = new List<JsonObject>();
        foreach (long id in mine.Keys.Union(theirs.Keys).Order())
        {
            mine.TryGetValue(id, out var m);
            theirs.TryGetValue(id, out var t);
            bases.TryGetValue(id, out var was);
            JsonObject? take;
            if (m != null && t != null)
                take = Seen(t) > Seen(m) ? t : m;
            else
            {
                var only = (m ?? t)!;
                // Taken out on the other side and not read again here since: out.
                take = was != null && Seen(only) <= Seen(was) ? null : only;
            }
            if (take != null)
                kept.Add((JsonObject)take.DeepClone());
        }
        var result = (JsonObject)l.DeepClone();
        result["shops"] = new JsonArray([.. kept]);
        // Where every shop stands: this computer's list, the other's shops it lacks added.
        if (l["all"] is JsonArray la && r["all"] is JsonArray ra)
        {
            var known = la.OfType<JsonArray>().Select(a => a[0]?.ToJsonString()).ToHashSet();
            var all = (JsonArray)la.DeepClone();
            foreach (var a in ra.OfType<JsonArray>().Where(a => !known.Contains(a[0]?.ToJsonString())))
                all.Add(a.DeepClone());
            result["all"] = all;
        }
        return result;
    }

    private static JsonObject History(JsonObject l, JsonObject r)
    {
        var result = (JsonObject)l.DeepClone();
        foreach (var (name, days) in r)
        {
            if (days is not JsonArray theirs)
                continue;
            if (result[name] is not JsonArray mine)
            {
                result[name] = theirs.DeepClone();
                continue;
            }
            var have = mine.OfType<JsonObject>().Select(d => d["day"]?.ToJsonString()).ToHashSet();
            foreach (var day in theirs.OfType<JsonObject>().Where(d => !have.Contains(d["day"]?.ToJsonString())))
                mine.Add(day.DeepClone());
        }
        return result;
    }
}
