using SekoBot.Memory;

namespace SekoBot.Bot;

internal sealed partial class BotEngine
{
    private Dictionary<string, Flips.Going> _flipPrices = [];
    private DateTime _flipPricesAt, _flipsNotedAt;

    /// <summary>A shop just read sells something far under what it really sells for (<see cref="Flips"/>): in the log and on
    /// Telegram, each sale once (also after a restart: it is written down for <see cref="FlipCard"/>).</summary>
    private void TellFlips(MarketBook book, OpenShop shop)
    {
        if (book.Sales is not { } sales || book.Own(shop.Owner))
            return;
        var now = DateTime.Now;
        string file = FlipCard.File(book.Folder ?? MarketFolder, book.Map);
        if (now - _flipPricesAt > TimeSpan.FromMinutes(10))
        {
            _flipPricesAt = now;
            _flipPrices = Flips.Prices(sales.All(), book.Own, now);
        }
        if (now - _flipsNotedAt > TimeSpan.FromHours(1))
        {
            _flipsNotedAt = now;
            FlipCard.Add(file, [.. Flips.Of(book.AllListings(), sales.All(), book.Own, MarketJunk, now)
                .Select(r => new FlipCard.Pick($"{r.Name}|{now:yyyy-MM-dd}", now, r.Name, r.Price, r.Pieces, r.Cost))], now);
        }
        var good = new List<(FlipCard.Pick Pick, double Profit, double PerDay)>();
        foreach (var item in shop.Items.Where(i => i.Bonuses.Count == 0 && i.Price > 0))
        {
            string name = book.Name(item);
            if (MarketJunk(name) || !_flipPrices.TryGetValue(name, out var going) || Flips.Gain(going, item.UnitPrice, item.Count) is not double profit || profit < Profile.MarketFlipLeast)
                continue;
            good.Add((new FlipCard.Pick($"{shop.Id}|{name}|{item.Price}|{item.Count}", now, name, going.Price, item.Count, item.Price), profit, going.PerDay));
        }
        var fresh = FlipCard.Add(file, [.. good.Select(g => g.Pick)], now).Select(p => p.Key).ToHashSet();
        good.RemoveAll(g => !fresh.Contains(g.Pick.Key));
        good.RemoveAll(g => !FirstTime("flip|" + g.Pick.Key)); // told by the other bot in this market
        if (good.Count == 0)
            return;
        string text = $"💹 Al-sat fırsatı, satıcı {shop.Owner}:" + string.Concat(good.OrderByDescending(g => g.Profit).Take(8).Select(g =>
            $"\n• {(g.Pick.Pieces > 1 ? $"{g.Pick.Pieces} × " : "")}{g.Pick.Name} — {MarketYang(g.Pick.Cost)}; tanesi {MarketYang(g.Pick.Price)}'a satılıyor, tahmini kâr {MarketYang(g.Profit)} (günde ~{g.PerDay:0.#} satış)"));
        _log(text.Replace("\n", " "));
        if (Profile.MarketFlipTell)
            Notify(text);
    }
}
