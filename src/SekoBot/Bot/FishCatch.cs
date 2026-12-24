using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>What this fishing has caught and what the market pays for it (the prices of the list saved on this computer).</summary>
internal sealed class FishCatch
{
    private readonly object _gate = new();
    private readonly Dictionary<int, int> _caught = [];
    private Dictionary<int, double> _prices = [];

    public void Clear()
    {
        lock (_gate)
            _caught.Clear();
    }

    public void Add(int vnum)
    {
        if (vnum <= 0)
            return;
        lock (_gate)
            _caught[vnum] = _caught.GetValueOrDefault(vnum) + 1;
    }

    /// <summary>Yang all of it would bring; 0: nothing caught, or no price known.</summary>
    public double Worth
    {
        get
        {
            lock (_gate)
                return _caught.Sum(c => c.Value * _prices.GetValueOrDefault(c.Key));
        }
    }

    /// <summary>The dearest of it first.</summary>
    public List<(string Name, int Count, double Worth)> Best(int most)
    {
        lock (_gate)
            return [.. _caught.Select(c => (ItemBook.NameOf(c.Key), c.Value, Worth: c.Value * _prices.GetValueOrDefault(c.Key))).OrderByDescending(c => c.Worth).ThenByDescending(c => c.Value).Take(most)];
    }

    /// <summary>The prices of what was caught, read anew (not on the window's thread: the list is long).</summary>
    public void Price(Func<int, double> of)
    {
        List<int> what;
        lock (_gate)
            what = [.. _caught.Keys];
        var prices = what.ToDictionary(v => v, of);
        lock (_gate)
            _prices = prices;
    }

    /// <summary>Prices by the newest market list saved here: what it really sold for, else what is asked, else the NPC's.</summary>
    public static Func<int, double> FromMarket(string? map, Func<string, bool> junk)
    {
        IReadOnlyDictionary<string, ItemStats> stats = new Dictionary<string, ItemStats>();
        var sold = new Dictionary<string, MarketSales.SoldItem>(MarketBook.NameComparer);
        if (map != null)
        {
            stats = MarketBook.Load(BotEngine.MarketFolder, map).Stats().DistinctBy(s => s.Name, MarketBook.NameComparer).ToDictionary(s => s.Name, MarketBook.NameComparer);
            foreach (var s in MarketSales.Load(BotEngine.MarketFolder, map).SoldSince(DateTime.Now))
                sold.TryAdd(s.Key, s);
        }
        return vnum =>
        {
            string name = ItemBook.NameOf(vnum);
            long shop = ItemBook.Get(vnum)?.Sell ?? 0;
            return junk(name) ? shop : Wealth.Price(name, "", shop, stats, sold).Price;
        };
    }

    /// <summary>"≈ 1,2 milyon yang (3 × Altın Yüzük, Levrek)"; empty: nothing to tell.</summary>
    public string Words()
    {
        double worth = Worth;
        return worth < 1 ? "" : $"≈ {BotEngine.MarketYang(worth)} yang ({string.Join(", ", Best(3).Where(b => b.Worth > 0).Select(b => (b.Count > 1 ? b.Count + " × " : "") + b.Name))})";
    }
}
