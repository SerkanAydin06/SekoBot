using System.Collections.Concurrent;

namespace SekoBot.Bot;

/// <summary>
/// Two bots watching one market read it together: a shop one has read is told to the others at once (over the line of
/// <see cref="UI.LiveLine"/>), and so is the one it goes to now. The shared pool brought the readings a quarter of an hour
/// late: the two went the same way a minute or two apart and opened the same shops (2026-12-25: 82 of 100 twice).
/// </summary>
internal static class MarketTogether
{
    /// <param name="Age">Seconds since it was read: the machines' clocks differ.</param>
    internal sealed record Reading(double Age, MarketBook.Shop Shop);
    /// <param name="Market">The server and the map.</param>
    /// <param name="Going">The shop gone to now; 0: none told.</param>
    internal sealed record Said(string Market, int Going, Reading[] Shops);

    /// <summary>A shop another goes to is left to it this long; told again this often while on the way.</summary>
    internal static readonly TimeSpan GoingHolds = TimeSpan.FromSeconds(25), GoingAgain = TimeSpan.FromSeconds(8);
    private const int MostWaiting = 60;

    private static readonly ConcurrentQueue<(string Market, int Going, MarketBook.Shop? Shop)> Out = new();
    private static readonly ConcurrentDictionary<(string Market, int Id), DateTime> Theirs = new();
    private static (string Market, int Id, DateTime Since, DateTime Told) _mine;

    /// <summary>The market watched here takes them in (set by the engine).</summary>
    public static volatile Action<Said>? Came;

    public static string Key(string folder, string map) => Path.GetFileName(folder.TrimEnd('\\', '/')) + "|" + map;

    /// <summary>A shop read here, for the others.</summary>
    public static void Read(string market, MarketBook.Shop shop) => Put((market, 0, shop));

    /// <summary>The shop gone to now.</summary>
    public static void Goes(string market, int id, DateTime now)
    {
        if (_mine.Market == market && _mine.Id == id && now - _mine.Told < GoingAgain)
            return;
        _mine = (market, id, _mine.Market == market && _mine.Id == id ? _mine.Since : now, now);
        Put((market, id, null));
    }

    /// <summary>Another bot goes to that shop now. The one we are on the way to ourselves stays ours (both yielding, neither would go).</summary>
    public static bool Left(string market, int id, DateTime now) =>
        Theirs.TryGetValue((market, id), out var at) && now - at < GoingHolds && !(_mine.Market == market && _mine.Id == id && now - _mine.Told < GoingHolds);

    private static void Put((string, int, MarketBook.Shop?) said)
    {
        Out.Enqueue(said);
        while (Out.Count > MostWaiting && Out.TryDequeue(out _)) { } // no line: the pool brings them
    }

    /// <summary>What waits to be told, one market's; null: nothing.</summary>
    public static Said? Take(DateTime now)
    {
        if (!Out.TryPeek(out var first))
            return null;
        var shops = new List<Reading>();
        int going = 0;
        while (shops.Count < 10 && Out.TryPeek(out var next) && next.Market == first.Market && Out.TryDequeue(out next))
            if (next.Shop is { } shop)
                shops.Add(new(Math.Max(0, (now - shop.Seen).TotalSeconds), shop));
            else
                going = next.Going;
        return new(first.Market, going, [.. shops]);
    }

    /// <summary>Another bot's word.</summary>
    public static void Heard(Said said, DateTime now)
    {
        if (said.Going != 0)
        {
            Theirs[(said.Market, said.Going)] = now;
            foreach (var old in Theirs.Where(t => now - t.Value > GoingHolds))
                Theirs.TryRemove(old.Key, out _);
        }
        if (said.Shops is { Length: > 0 })
            Came?.Invoke(said);
    }

    internal static void Forget()
    {
        Out.Clear();
        Theirs.Clear();
        _mine = default;
    }
}
