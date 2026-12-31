namespace SekoBot.Bot;

/// <summary>
/// The market as the bots read it, where no game runs (the center): the list saved last, read anew when the pool brought a
/// later one, and between two of those what the bots tell each other shop by shop (<see cref="MarketTogether"/>).
/// </summary>
internal sealed class SavedMarket(Func<string> folder) : IDisposable
{
    private readonly Lock _gate = new();
    private string? _file;
    private DateTime _write;
    private volatile MarketBook? _book;
    private volatile string _key = "";
    private bool _listens;

    public MarketBook? Book => _book;
    public MarketHistory? History { get; private set; }

    /// <summary>Reads the list if there is a later one (slow: on a worker).</summary>
    public void Read()
    {
        lock (_gate)
        {
            string at = folder();
            if (BotEngine.LatestMarketMap(at) is not string map)
                return;
            string file = MarketBook.Stem(at, map) + ".json";
            var write = File.GetLastWriteTimeUtc(file);
            if (_book != null && file == _file && write == _write)
                return;
            var book = MarketBook.Load(at, map);
            if (book.Shops == 0 && _book != null && file == _file)
                return; // just being written: the next look
            if (_book is { } before && file == _file)
                book.KeepLater(before);
            foreach (var r in MarketTogether.Lately(MarketTogether.Key(at, map), DateTime.UtcNow))
                book.TakeReading(r.Shop, r.Age, DateTime.Now, book.ListedAt);
            book.Sales = MarketSales.Load(at, map);
            History = MarketHistory.Load(at, map);
            (_file, _write, _key, _book) = (file, write, MarketTogether.Key(at, map), book);
            if (!_listens)
                MarketTogether.Overheard += Hear;
            _listens = true;
        }
    }

    /// <summary>A later list was written since (quick).</summary>
    public bool Waiting()
    {
        if (_book == null || _file is not { } file)
            return BotEngine.LatestMarketMap(folder()) != null;
        try { return File.GetLastWriteTimeUtc(file) != _write; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    internal void Hear(MarketTogether.Said said)
    {
        if (_book is not { } book || said.Market != _key)
            return;
        foreach (var s in said.Shops ?? [])
            if (s?.Shop != null)
                book.TakeReading(s.Shop, s.Age, DateTime.Now, book.ListedAt);
    }

    public void Dispose() => MarketTogether.Overheard -= Hear;
}
