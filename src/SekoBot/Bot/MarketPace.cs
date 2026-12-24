namespace SekoBot.Bot;

/// <summary>What a bot at the market did: the round, shops read, how many a minute lately, finds.</summary>
internal sealed record ShopNote(int Round, int Read, double PerMinute, int Deals, int Wanted)
{
    /// <summary>Slower than this it isn't well (2026-12-25: 18 a minute, hours later 3 in a game that had grown heavy).</summary>
    internal const double Slow = 6;
    internal bool IsSlow => PerMinute > 0 && PerMinute < Slow;

    private static readonly System.Globalization.CultureInfo Tr = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
    internal string Pace => PerMinute > 0 ? PerMinute.ToString("0.#", Tr) : "—";
    internal string Line => $"🛒 {Read.ToString("N0", Tr)} dükkân" + (PerMinute > 0 ? $" · dakikada {Pace}" + (IsSlow ? " (yavaş)" : "") : "") + $" · {Deals} kelepir · {Wanted} aranan";
}

/// <summary>Shops read a minute over the last ten minutes: the round's average hides that it is slow now.</summary>
internal sealed class MarketPace
{
    internal static readonly TimeSpan Over = TimeSpan.FromMinutes(10), Least = TimeSpan.FromMinutes(1);
    private readonly Queue<DateTime> _at = [];
    private DateTime? _from;

    public void Clear()
    {
        lock (_at)
        {
            _from = null;
            _at.Clear();
        }
    }

    public void Add(DateTime now)
    {
        lock (_at)
        {
            _from ??= now;
            _at.Enqueue(now);
            Drop(now);
        }
    }

    /// <summary>0: not known yet.</summary>
    public double PerMinute(DateTime now)
    {
        lock (_at)
        {
            Drop(now);
            var span = _from is not DateTime from ? TimeSpan.Zero : now - from < Over ? now - from : Over;
            return span < Least ? 0 : _at.Count / span.TotalMinutes;
        }
    }

    private void Drop(DateTime now)
    {
        while (_at.TryPeek(out var first) && now - first > Over)
            _at.Dequeue();
    }
}
