using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>Everything known of one item, for its card: prices, where it is sold, what drops it, who has it.</summary>
internal sealed record ItemFacts(string Name, string Bonuses, int Vnum, ItemInfo? Info, ItemStats? Stats, List<DayPrice> Days, MarketSales.SoldItem? Sold,
    List<MarketListing> Sales, List<ItemFacts.Dropper> From, List<(string Who, int Count)> Held, bool MarketRead)
{
    /// <param name="Seen">How often it dropped in <paramref name="Kills"/> kills.</param>
    internal sealed record Dropper(string Mob, int Level, string Map, int Kills, int Seen)
    {
        public double Chance => Kills > 0 ? (double)Seen / Kills : 0;
    }

    /// <summary>The market as last read: its list, prices, history and real sales.</summary>
    internal sealed record Market(MarketBook Book, IReadOnlyDictionary<string, ItemStats> Stats, MarketHistory History, IReadOnlyDictionary<string, MarketSales.SoldItem> Sold);

    public string Key => MarketPrice.Key(Name, Bonuses);

    /// <summary>Its number: the item table's, else a listing's.</summary>
    internal static int VnumOf(string name) => ItemBook.All().FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.CurrentCultureIgnoreCase))?.Vnum ?? 0;

    /// <param name="bag">The bag here now (null: no game): counted instead of what this character last told.</param>
    public static ItemFacts Of(string name, string bonuses, Market? market, Dictionary<string, Dictionary<int, MobDrops>> drops, IReadOnlyDictionary<int, MobKind> kinds,
        IEnumerable<(string Who, IEnumerable<(int Vnum, int Count)> Lots)> bags)
    {
        int vnum = VnumOf(name);
        string key = MarketPrice.Key(name, bonuses);
        var sales = market?.Book.Listings(name).Where(l => MarketPrice.Key(l.Name, l.Bonuses) == key).ToList() ?? [];
        if (vnum == 0 && sales.Count > 0)
            vnum = sales[0].Vnum;
        var from = vnum == 0 ? [] : drops.Where(m => m.Key != "_none")
            .SelectMany(m => m.Value.Where(k => k.Value.Kills > 0 && k.Value.Items.ContainsKey(vnum))
                .Select(k => new Dropper(kinds.GetValueOrDefault(k.Key)?.Name ?? $"Mob {k.Key}", kinds.GetValueOrDefault(k.Key)?.Level ?? 0, MapNames.Name(m.Key), k.Value.Kills, k.Value.Items[vnum])))
            // Seen dropping once in a handful of kills says little: the often seen first.
            .OrderByDescending(d => d.Kills >= MobWorth.SureKills).ThenByDescending(d => d.Chance).ToList();
        var held = vnum == 0 ? [] : bags.Select(b => (b.Who, Count: b.Lots.Where(l => l.Vnum == vnum).Sum(l => Math.Max(1, l.Count)))).Where(b => b.Count > 0)
            .OrderByDescending(b => b.Count).ToList();
        return new(name, bonuses, vnum, vnum > 0 ? ItemBook.Get(vnum) : null, market?.Stats.GetValueOrDefault(key),
            [.. (market?.History.Of(key) ?? []).Where(d => d.Way == MarketHistory.MarketWay && d.Average > 0).TakeLast(30)], market?.Sold.GetValueOrDefault(key),
            sales, from, held, market != null);
    }
}
