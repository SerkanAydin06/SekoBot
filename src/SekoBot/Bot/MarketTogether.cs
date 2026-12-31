using System.Collections.Concurrent;
using System.Text.Json;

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
    /// <param name="Told">Finds told to the user already: one message is enough.</param>
    internal sealed record Said(string Market, int Going, Reading[] Shops, string[]? Told = null);

    /// <summary>A shop another goes to is left to it this long; told again this often while on the way.</summary>
    internal static readonly TimeSpan GoingHolds = TimeSpan.FromSeconds(25), GoingAgain = TimeSpan.FromSeconds(8);
    private const int MostWaiting = 60;

    private static readonly ConcurrentQueue<(string Market, int Going, MarketBook.Shop? Shop, string? Told)> Out = new();
    private static readonly ConcurrentDictionary<(string Market, int Id), DateTime> Theirs = new();
    private static (string Market, int Id, DateTime Since, DateTime Told) _mine;

    /// <summary>The market watched here takes them in (set by the engine).</summary>
    public static volatile Action<Said>? Came;

    /// <summary>Any reading heard, for a window that only shows the market (no game here).</summary>
    public static event Action<Said>? Overheard;

    /// <summary>The others' readings are kept this long: a bot that farms or fishes has no list in memory, and the pool's is up
    /// to a quarter of an hour old when it is read. Packed: a whole market is some 45 MB as objects.</summary>
    internal static readonly TimeSpan KeptFor = TimeSpan.FromMinutes(55);
    private static readonly ConcurrentDictionary<(string Market, int Id), (DateTime Seen, byte[] Shop)> Recent = new();
    private static DateTime _tidiedAt;

    /// <summary>What the others read of that market lately, for a list just read from its file.</summary>
    public static List<Reading> Lately(string market, DateTime now) =>
        [.. Recent.Where(r => r.Key.Market == market && now - r.Value.Seen < KeptFor)
            .Select(r => new Reading(Math.Max(0, (now - r.Value.Seen).TotalSeconds), JsonSerializer.Deserialize<MarketBook.Shop>(Pool.PoolFiles.Unpack(r.Value.Shop))!))];

    public static string Key(string folder, string map) => Path.GetFileName(folder.TrimEnd('\\', '/')) + "|" + map;

    /// <summary>A shop read here, for the others.</summary>
    public static void Read(string market, MarketBook.Shop shop) => Put((market, 0, shop, null));

    /// <summary>A find told to the user here.</summary>
    public static void Told(string market, string key) => Put((market, 0, null, key));

    /// <summary>The shop gone to now.</summary>
    public static void Goes(string market, int id, DateTime now)
    {
        if (_mine.Market == market && _mine.Id == id && now - _mine.Told < GoingAgain)
            return;
        _mine = (market, id, _mine.Market == market && _mine.Id == id ? _mine.Since : now, now);
        Put((market, id, null, null));
    }

    /// <summary>Another bot goes to that shop now. The one we are on the way to ourselves stays ours (both yielding, neither would go).</summary>
    public static bool Left(string market, int id, DateTime now) =>
        Theirs.TryGetValue((market, id), out var at) && now - at < GoingHolds && !(_mine.Market == market && _mine.Id == id && now - _mine.Told < GoingHolds);

    private static void Put((string, int, MarketBook.Shop?, string?) said)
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
        var told = new List<string>();
        int going = 0;
        while (shops.Count < 10 && Out.TryPeek(out var next) && next.Market == first.Market && Out.TryDequeue(out next))
            if (next.Shop is { } shop)
                shops.Add(new(Math.Max(0, (now - shop.Seen).TotalSeconds), shop));
            else if (next.Told is { } key)
                told.Add(key);
            else
                going = next.Going;
        return new(first.Market, going, [.. shops], told.Count > 0 ? [.. told] : null);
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
        foreach (var s in said.Shops ?? [])
            if (s?.Shop != null && s.Age is >= 0 and < 3600)
            {
                var seen = now - TimeSpan.FromSeconds(s.Age);
                if (!Recent.TryGetValue((said.Market, s.Shop.Id), out var had) || had.Seen < seen)
                    Recent[(said.Market, s.Shop.Id)] = (seen, Pool.PoolFiles.Pack(JsonSerializer.SerializeToUtf8Bytes(s.Shop)));
            }
        if ((now - _tidiedAt).Duration() > TimeSpan.FromMinutes(5))
        {
            _tidiedAt = now;
            foreach (var old in Recent.Where(r => now - r.Value.Seen > KeptFor))
                Recent.TryRemove(old.Key, out _);
        }
        if (said.Shops is { Length: > 0 } || said.Told is { Length: > 0 })
        {
            Came?.Invoke(said);
            Overheard?.Invoke(said);
        }
    }

    internal static void Forget()
    {
        Out.Clear();
        Theirs.Clear();
        Recent.Clear();
        (_mine, _tidiedAt) = (default, default);
    }
}
