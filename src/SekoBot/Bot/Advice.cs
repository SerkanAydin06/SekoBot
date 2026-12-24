using SekoBot.UI;

namespace SekoBot.Bot;

/// <summary>
/// What the records say could go better, in a line each ("/oneri" on Telegram): a place that brings more experience, points
/// nobody spent, things in the bags the market pays much for, a player who kills again and again, a slow connection.
/// Only told: nothing is changed by itself.
/// </summary>
internal static class Advice
{
    /// <summary>A place is told of when it brings this many times what the bot's own does, both farmed at this long (minutes).</summary>
    internal const double BetterPlace = 1.25, PlaceMinutes = 60;
    /// <summary>Of characters at most this many levels apart.</summary>
    internal const int LevelsApart = 2;
    internal const double WorthTelling = 300_000, SlowPing = 1.6, SlowFrom = 170, DeathsHour = 1;

    /// <param name="Icon">What it is about.</param>
    internal sealed record Tip(string Icon, string Title, string Why);

    public static List<Tip> Of(IReadOnlyList<(string Name, BotCard Card)> bots, IReadOnlyList<FarmPlaces.Place> places, IEnumerable<(string Name, DeathNote Of)> deaths,
        IReadOnlyList<SellList.Row> sell, IReadOnlyDictionary<string, double> ping, DateTime now)
    {
        var tips = new List<Tip>();
        foreach (var (name, card) in bots)
        {
            if (card.Mode == "Farm" && card.Place is { } at && Elsewhere(name, at, places) is var (place, there, here))
                tips.Add(new("📍", $"{name} için daha iyi yer: {MapNames.Name(place.Map)} ({place.X}, {place.Y})", $"{(place.Mobs.Length > 0 ? place.Mobs + ". " : "")}Şimdiki yerinde saatte {TelegramHub.Short((long)here)}, orada yakın seviyeli botlar saatte {TelegramHub.Short((long)there)} kazandı."));
            if (card.Mode == "Farm" && card.Place is { } spot && places.FirstOrDefault(p => Here(p, spot))?.Who.Find(w => Same(w.Name, name)) is { Farm: >= PlaceMinutes } mine && mine.Deaths / (mine.Farm / 60) >= DeathsHour)
                tips.Add(new("💀", $"{name} bu yerde çok ölüyor", $"Son 7 günde burada {mine.Farm / 60:0.#} saatte {mine.Deaths} ölüm."));
            if (card.Points.Length > 0)
                tips.Add(new("⬆", $"{name}: dağıtılmamış puan var", card.Points + ". Dağıtınca daha hızlı keser, daha az can yer."));
        }
        foreach (var killer in deaths.Where(d => d.Of.Killer.Length > 0 && now - d.Of.At < TimeSpan.FromDays(1)).GroupBy(d => d.Of.Killer).Where(g => g.Count() >= 3))
            tips.Add(new("⚔", $"{killer.Key} son 24 saatte {killer.Count()} kez öldürdü", $"Ölen: {string.Join(", ", killer.Select(k => k.Name).Distinct())}. Analiz → Oyuncular'dan kara listeye eklersen onu gören bot oyundan çıkıp bekler."));
        if (sell.Where(r => r.Sure && !r.BotSells && r.Worth >= WorthTelling).OrderByDescending(r => r.Worth).Take(3).ToList() is { Count: > 0 } worth)
            tips.Add(new("🏪", "Çantalarda pazarda iyi satılan eşya var", string.Join(" · ", worth.Select(r => $"{(r.Count > 1 ? r.Count + " × " : "")}{r.Name} ({r.Who}) ≈ {BotEngine.MarketYang(r.Worth)}"))));
        if (ping.Count > 1 && ping.Values.Order().ElementAt((ping.Count - 1) / 2) is var usual)
            foreach (var (name, ms) in ping.Where(p => p.Value >= SlowFrom && p.Value >= usual * SlowPing))
                tips.Add(new("📶", $"{name} bağlantısı yavaş: {ms:0} ms", $"Öbür botlarda {usual:0} ms civarı. Ayrıntı: Analiz → Ping."));
        return tips;
    }

    /// <summary>From the records of <paramref name="folder"/>: the bots heard of lately.</summary>
    /// <param name="sell">What is in the bags to sell; null: the market isn't known.</param>
    public static List<Tip> Read(string folder, IReadOnlyList<SellList.Row>? sell, DateTime now)
    {
        var bots = BotWatch.Read(folder).Where(l => DateTime.UtcNow - l.Seen < TelegramHub.Gone).Select(l => (l.Name, l.Card)).OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var from = DateTime.UtcNow.AddHours(-3);
        var ping = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, book) in LinkBook.All(folder))
            if (bots.Any(b => Same(b.Name, name)) && LinkBook.Sum(book.Steps.Where(s => s.At >= from), from) is { N: >= 100, Mean: double ms })
                ping[name] = ms;
        return Of(bots, FarmPlaces.Of(Growth.All(folder).Select(a => (a.Key, a.Value.Places)), now.Date.AddDays(-6)), DeathBook.All(folder), sell ?? [], ping, now);
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static bool Here(FarmPlaces.Place p, PlaceNote at) => FarmPlaces.Same(p.Map, p.X, p.Y, at.Map, at.X, at.Y);

    /// <summary>The place characters of about its level earn clearly more at, with an hour's experience there and here.</summary>
    internal static (FarmPlaces.Place Place, double There, double Here)? Elsewhere(string name, PlaceNote at, IReadOnlyList<FarmPlaces.Place> places)
    {
        if (places.FirstOrDefault(p => Here(p, at))?.Who.Find(w => Same(w.Name, name)) is not { Farm: >= PlaceMinutes, ExpHour: > 0 and double here } me)
            return null;
        (FarmPlaces.Place, double, double)? best = null;
        foreach (var p in places.Where(p => !Here(p, at)))
        {
            var like = p.Who.Where(w => Math.Abs(w.Level - me.Level) <= LevelsApart).ToList();
            double farm = like.Sum(w => w.Farm), there = farm >= PlaceMinutes ? like.Sum(w => (double)w.Exp) / (farm / 60) : 0;
            if (there >= here * BetterPlace && there > (best?.Item2 ?? 0) && like.Sum(w => w.Deaths) / (farm / 60) < DeathsHour)
                best = (p, there, here);
        }
        return best;
    }
}
