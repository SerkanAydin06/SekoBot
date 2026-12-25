using System.Collections.Concurrent;
using System.Diagnostics.Tracing;

namespace SekoBot.Bot;

/// <summary>What kind of data PARDUS throws away the most, listened to for a few seconds (told in the "🖥 Yük" line in the
/// market): .NET names one in every 100 KB asked for. The jobs <see cref="WorkShare"/> knows made 3 of 50 MB a second (2026-12-25).</summary>
internal sealed class AllocShare : EventListener
{
    private const EventKeywords Gc = (EventKeywords)0x1;
    private readonly ConcurrentDictionary<string, long> _bytes = new();
    private readonly System.Diagnostics.Stopwatch _since = System.Diagnostics.Stopwatch.StartNew();

    protected override void OnEventSourceCreated(EventSource source)
    {
        if (source.Name == "Microsoft-Windows-DotNETRuntime")
            EnableEvents(source, EventLevel.Verbose, Gc);
    }

    protected override void OnEventWritten(EventWrittenEventArgs e)
    {
        // The field is null for events that come while the base is still being made.
        if (_bytes is not { } bytes || e.EventName?.StartsWith("GCAllocationTick", StringComparison.Ordinal) != true || e.PayloadNames is not { } names || e.Payload is not { } values)
            return;
        int amount = names.IndexOf("AllocationAmount64"), type = names.IndexOf("TypeName");
        if (amount >= 0 && type >= 0 && values[type] is string name)
            bytes.AddOrUpdate(name, Convert.ToInt64(values[amount]), (_, had) => had + Convert.ToInt64(values[amount]));
    }

    /// <summary>"Byte[] 31,2, String 9,4": MB a second, the most first.</summary>
    // A copy: sorting the dictionary itself fails when a kind comes in meanwhile.
    public string Line() => Line(_bytes.ToArray(), _since.Elapsed.TotalSeconds);

    /// <summary>For a test: other tests running beside it throw away more.</summary>
    internal bool Heard(string type) => _bytes.ToArray().Any(b => Short(b.Key) == type);

    internal static string Line(IEnumerable<KeyValuePair<string, long>> bytes, double seconds) => string.Join(", ", bytes.OrderByDescending(b => b.Value).Take(6)
        .Select(b => $"{Short(b.Key)} {b.Value / 1048576d / Math.Max(1, seconds):0.0}"));

    /// <summary>Without the namespaces: "System.Collections.Generic.List`1[System.Int32]" → "List`1[Int32]".</summary>
    private static string Short(string type)
    {
        string name = System.Text.RegularExpressions.Regex.Replace(type, @"[A-Za-z_][A-Za-z0-9_]*\.", "");
        return name.Length > 60 ? name[..60] + "…" : name;
    }
}
