using SekoBot.Config;
using SekoBot.Input;
using SekoBot.Memory;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// Buying potions at the "Market" NPC (9003: it sells HP and MP potions in packs of 5, 20 and 200): on every
/// trip to it (selling) the potions on the HP / MP keys are filled up when below <see cref="BotProfile.BuyPotionsBelow"/>,
/// up to <see cref="BotProfile.BuyPotionsUpTo"/>; running low without anything to sell, a trip is made for them
/// alone. The same potion as on the key is bought, by right-clicking its pack (bought at once).
/// </summary>
internal sealed partial class BotEngine
{
    /// <summary>The NPCs selling potions (the general market).</summary>
    internal static readonly HashSet<int> PotionShops = [9003];

    /// <summary>A potion to buy: the key it is on, the item, how many there are, how many are wanted.</summary>
    internal readonly record struct PotionNeed(string Kind, int Vnum, int Have, int Want);

    /// <summary>
    /// The potions on the HP / MP keys below the line (a trip is due). <paramref name="topUp"/>: at the shop anyway —
    /// every one short of the target is filled up (the user: the HP potions at 500 should come along with the MP).
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string Character, int Vnum), int> _unconfirmedPotions = new();

    internal static bool StockStillPending(int before, int? current) => !current.HasValue || current.Value == before;

    private List<PotionNeed> PotionNeeds(WorldSnapshot world, BotProfile p, bool topUp = false)
    {
        var needs = new List<PotionNeed>();
        if (!p.BuyPotions || !BagRead(world))
            return needs;
        long yang = (world.Progress?.Yang ?? 0) + SaleValue(world, p);
        foreach (var (kind, key) in new[] { ("HP", p.Keys.HpPotion), ("MP", p.Keys.MpPotion) })
            if (Potion(world, key) is { Vnum: int vnum } potion
                && (!_unconfirmedPotions.TryGetValue((CharacterName, vnum), out int previous)
                    || !StockStillPending(previous, KindCount(world.Progress!, kind)))
                // Not bought last time (not sold there, or the yang didn't reach): no trip for it alone for a while.
                // At the shop anyway (topUp) it is tried again.
                && (topUp || !CouldntBuy(vnum, yang, DateTime.Now))
                && Math.Max(potion.InBag, KindCount(world.Progress!, kind)) is int have
                && have < (topUp ? p.BuyPotionsUpTo * TopUpShare : p.BuyPotionsBelow))
                needs.Add(new PotionNeed(kind, vnum, have, p.BuyPotionsUpTo));
        return needs;
    }

    /// <summary>
    /// A potion that couldn't be bought at the shop (when, with how much yang). Seen 2026-12-01: the HP potion's pack
    /// was dearer than the yang left over the yang to keep; the bot walked 190 m for it three times in 15 minutes, once
    /// nearly dying on the way.
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string Character, int Vnum), (DateTime At, long Yang)> _couldntBuy = new();

    /// <summary>A potion not bought isn't walked for again before this long, unless the yang grew well.</summary>
    internal static readonly TimeSpan CouldntBuyFor = TimeSpan.FromHours(1);

    private bool CouldntBuy(int vnum, long yangNow, DateTime now) =>
        _couldntBuy.TryGetValue((CharacterName, vnum), out var miss) && StillCouldntBuy(miss.At, miss.Yang, yangNow, now);

    /// <summary>Whether a potion not bought at <paramref name="at"/> with <paramref name="yangThen"/> is still not worth a trip:
    /// within <see cref="CouldntBuyFor"/>, and the yang not grown by half again (at least 10 000).</summary>
    internal static bool StillCouldntBuy(DateTime at, long yangThen, long yangNow, DateTime now) =>
        now - at < CouldntBuyFor && yangNow < Math.Max(yangThen * 3 / 2, yangThen + 10_000);

    /// <summary>
    /// Whether the bag was really read: the character always wears something, so nothing at all means it wasn't (seen
    /// 2026-11-27: going to the login screen and just after logging in, "0 potions" — the bot stopped, or walked 389 m
    /// to the shop for potions it had).
    /// </summary>
    internal static bool BagRead(WorldSnapshot world) => world.Progress is { Inventory.Count: > 0 };

    /// <summary>At the shop, a potion with less than this share of the target is filled up.</summary>
    internal const double TopUpShare = 0.9;

    /// <summary>Running low on potions with a potion shop known on this map: a trip just for them is due.</summary>
    private bool PotionTripDue(GameState state, BotProfile p)
    {
        if (!p.BuyPotions || _selling || SellWaiting || World is not { } world || state.Dead || state.Attackers.Count > 0
            || state.Targets.Any(t => t.AttacksMe))
            return false; // on the way to the farm area too: the potions first (the user), then on to the area
        return PotionsWorthTrip(world, p) && PotionShop(world) != null;
    }

    /// <summary>When potions were last bought (or not, for want of yang) at the shop.</summary>
    private DateTime _potionsBoughtAt = DateTime.MinValue;
    /// <summary>No walk for potions alone sooner than this after the last one; for mana alone, longer.</summary>
    internal static readonly TimeSpan PotionTripGap = TimeSpan.FromMinutes(15), ManaTripGap = TimeSpan.FromMinutes(30);

    /// <summary>A potion runs low and the yang, with what the sale brings, buys enough of it to walk there.</summary>
    private bool PotionsWorthTrip(WorldSnapshot world, BotProfile p)
    {
        var low = PotionNeeds(world, p);
        if (low.Count == 0 || DateTime.Now - _potionsBoughtAt < (low.Any(n => n.Kind == "HP") ? PotionTripGap : ManaTripGap))
            return false;
        var kinds = PotionNeeds(world, p, topUp: true).Select(n => PlanKind(n, p, null)).ToList();
        return PotionPlan.WorthTrip(kinds, SpareYang(world, p) + SaleValue(world, p), p.BuyPotionsBelow);
    }

    /// <summary>Potions are saved from this many HP potions on, until there are this many again.</summary>
    internal const int SaveBelow = 30, SaveUntil = 60;
    private bool _savePotions;
    private TimeSpan _saveLookedAt = TimeSpan.FromDays(-1);

    /// <summary>Few HP potions and no trip for more for now (the yang doesn't reach): farmed sparingly meanwhile
    /// (seen 2027-01-01: a level 10 drinks potions for 10 000 yang an hour and earns 6 000; out of them the bot stops).</summary>
    private bool SavePotions(WorldSnapshot? world, BotProfile p, TimeSpan now)
    {
        if (!p.BuyPotions)
            return _savePotions = false;
        if (world == null || !BagRead(world) || now - _saveLookedAt < TimeSpan.FromSeconds(3))
            return _savePotions;
        _saveLookedAt = now;
        int left = KindCount(world.Progress!, "HP");
        return _savePotions = left < Math.Min(_savePotions ? SaveUntil : SaveBelow, p.BuyPotionsBelow) && PotionShop(world) != null && (SellWaiting || !PotionsWorthTrip(world, p));
        // After a trip that failed none begins for a while: saved then too, whatever the yang.
        // Under the line to go (BuyPotionsBelow) in any case: above it no trip is due yet, which says nothing about the yang
        // (seen 2027-01-01: saving from 59 potions on, a third of the mobs an hour, with the line at 50).
    }

    /// <summary>What a potion cost at the shop, once seen (kind and size → yang for one).</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string Kind, int Size), long> _potionPrices = new();

    private PotionPlan.Kind PlanKind(PotionNeed need, BotProfile p, NpcShopScreen? shop)
    {
        int size = need.Kind == "HP" ? p.BuyHpPotionSize : p.BuyMpPotionSize;
        var packs = shop?.Slots.Where(s => s.Price > 0 && PotionToBuy(ItemBook.Get(s.Vnum)?.Name, need.Kind, size)).ToList();
        if (packs is { Count: > 0 })
            _potionPrices[(need.Kind, size)] = packs.Max(s => (long)s.Price);
        // Not seen yet: the small ones cost 30 and 120 (seen 2026-12-25), the others three and five times that.
        long price = _potionPrices.TryGetValue((need.Kind, size), out long seen) ? seen
            : (need.Kind == "HP" ? 30 : 120) * (size switch { 0 => 1, 1 => 3, _ => 5 });
        return new(need.Kind, need.Have, need.Want, price, need.Kind == "HP" ? _session.HpPotionsUsed : _session.MpPotionsUsed);
    }

    /// <summary>What the shop pays for the things in the bag to sell (they are sold before the potions are bought).</summary>
    private long SaleValue(WorldSnapshot world, BotProfile p) => !p.SellToNpc ? 0 :
        SaleValue(world.Progress?.Inventory ?? [], i => ShouldSell(i, p, BotLooted) || ShouldThrow(i, p, BotPicked));

    internal static long SaleValue(IEnumerable<InventoryItem> bag, Func<InventoryItem, bool> sold) =>
        bag.Where(i => i.Slot >= CharacterProgress.FirstBagSlot && i.Count > 0 && sold(i)).Sum(i => (long)(ItemBook.Get(i.Vnum)?.Sell ?? 0) * i.Count);

    /// <summary>Worth going for potions: enough yang over the yang to keep, with what the sale brings (2026-12-17: the last
    /// potion drunk with 3 000 yang not there and the bag full of things to sell).</summary>
    private bool CanPay(WorldSnapshot world, BotProfile p) => SpareYang(world, p) + SaleValue(world, p) >= MinPotionYang;

    /// <summary>The yang that may be spent: what there is over the yang to keep (the user's setting).</summary>
    private static long SpareYang(WorldSnapshot world, BotProfile p) => (world.Progress?.Yang ?? 0) - Math.Max(0, p.KeepYang);

    /// <summary>At the shop, a purchase that doesn't go through is tried this many times; then again after this long.</summary>
    internal const int BuySlips = 8;
    internal static readonly TimeSpan SlipRetry = TimeSpan.FromMinutes(3);

    /// <summary>Not worth the walk with less yang than this.</summary>
    internal const long MinPotionYang = 3000;

    /// <summary>The nearest known potion shop on the map.</summary>
    private NpcBook.Place? PotionShop(WorldSnapshot world) =>
        NpcBook.Shared.On(world.MapName, world.Player).FirstOrDefault(n => PotionShops.Contains(n.Vnum)
            && new Vec3(n.X, n.Y, n.Z).DistanceXY(world.Player) <= SellTripRange);

    /// <summary>
    /// At the potion shop with its window open: the potions wanted bought (the biggest pack each time, right
    /// click), as long as the bag takes them and the yang lasts. Returns what was bought, in words (empty: nothing).
    /// </summary>
    private async Task<string> BuyPotionsAsync(InputExecutor input, BotProfile p, CancellationToken token)
    {
        var bought = new List<string>();
        if (World is not { } world)
            return "";
        bool hpMissed = false, anySlip = false;
        // The yang shared between the kinds before anything is bought.
        var needs = PotionNeeds(world, p, topUp: true);
        NpcShopScreen? open;
        lock (_worldGate)
            open = _world?.ReadNpcShop();
        long purse = SpareYang(world, p);
        var plan = needs.Select(n => PlanKind(n, p, open)).ToList();
        int[] targets = PotionPlan.Targets(plan, purse);
        if (plan.Count > 1 && targets.Where((t, i) => t < plan[i].Want).Any())
            _log($"🧪 Yang hepsine yetmiyor ({purse:N0}); dengeli alınıyor: " +
                 string.Join(", ", plan.Select((k, i) => $"{(k.Name == "HP" ? "can" : "mana")} {k.Have} → {targets[i]}")) + ".");
        for (int kind = 0; kind < needs.Count; kind++) // the HP potions first
        {
            int full = needs[kind].Want;
            var need = needs[kind] with { Want = targets[kind] };
            // Its own part of the yang; the last kind may spend what the packs of the others left.
            long budget = kind == needs.Count - 1 ? long.MaxValue : (targets[kind] - need.Have) * plan[kind].Price;
            bool all = need.Want >= full;
            // The HP potions not got by a slip: their yang isn't spent on mana (2026-12-16: 90 mana potions for 10 800 yang,
            // not one HP potion, and the bot ran dry an hour later).
            if (hpMissed && need.Kind == "MP")
            {
                _log("🧪 Kırmızı iksir eksik kaldı; yang ona kalsın diye mavi iksir alınmadı.");
                continue;
            }
            string why = "";
            int slips = 0;
            bool slipped = false;
            async Task<bool> TryAgain(string what)
            {
                why = what;
                slipped = ++slips >= BuySlips;
                await Task.Delay(400, token);
                return !slipped;
            }
            // The potion chosen in the settings (small by default), not the one on the key: that may be one a new
            // character is given, which no shop sells.
            int size = need.Kind == "HP" ? p.BuyHpPotionSize : p.BuyMpPotionSize;
            string wanted = PotionToBuyName(need.Kind, size);
            int have = need.Have, got = 0;
            var key = (CharacterName, need.Vnum);
            bool pending = false;
            long spent = 0;
            // None of it by the plan (the yang goes to the kind there is less of): nothing failed, so no hour without a
            // trip for it either (seen 2027-01-01: 267 HP potions, 65 mana ones bought, and HP put off for an hour).
            if (have >= need.Want)
                continue;
            for (int round = 0; round < 25 + BuySlips && have < need.Want; round++)
            {
                token.ThrowIfCancellationRequested();
                NpcShopScreen? shop;
                lock (_worldGate)
                    shop = _world?.ReadNpcShop();
                if (shop == null)
                {
                    if (await TryAgain("dükkân penceresi okunamadı"))
                        continue;
                    break;
                }
                // The biggest pack not overshooting much (200 / 20 / 5).
                var packs = shop.Slots.Where(s => PotionToBuy(ItemBook.Get(s.Vnum)?.Name, need.Kind, size))
                    .OrderByDescending(s => s.Count).ToList();
                if (packs.Count == 0)
                {
                    why = "bu dükkânda satılmıyor";
                    break;
                }
                long yang = World?.Progress?.Yang ?? 0;
                var pack = packs.FirstOrDefault(s => have + s.Count <= need.Want + (all ? s.Count / 2 : 0)
                    && (long)s.Price * s.Count <= yang - p.KeepYang && (all || (long)s.Price * s.Count <= budget - spent));
                if (pack.Vnum == 0)
                {
                    // The yang doesn't reach, or the rest is too small for a pack.
                    long cheapest = packs.Min(s => (long)s.Price * s.Count);
                    if (got == 0 && cheapest > yang - p.KeepYang)
                        why = $"yang yetmiyor: en küçük paket {cheapest:N0}, harcanabilir {Math.Max(0, yang - p.KeepYang):N0} yang" +
                              (p.KeepYang > 0 ? $" (cepte kalacak {p.KeepYang:N0})" : "");
                    break;
                }
                var center = new Point(pack.At.X + pack.At.Width / 2, pack.At.Y + pack.At.Height / 2);
                var target = BagCleaner.DropClickPoint(center, pack.At);
                if (Count() is not int before)
                {
                    _log("İksir sayısı okunamadı; satın alma durduruldu.");
                    break;
                }
                if (_unconfirmedPotions.TryGetValue(key, out int previous) && StockStillPending(previous, before))
                {
                    pending = true;
                    break;
                }
                if (before >= need.Want || before + pack.Count > need.Want + (all ? pack.Count / 2 : 0))
                    break;
                bool SlotStillValid()
                {
                    lock (_worldGate)
                        return _world?.ReadNpcShop() is { } current && current.ShopId == shop.ShopId
                            && current.Slots.Any(s => s.Vnum == pack.Vnum && s.Count == pack.Count
                            && s.Price == pack.Price && s.At.Contains(target));
                }
                // Record before dispatch: cancellation can arrive after the mouse button went down.
                _unconfirmedPotions[key] = before;
                if (!await input.ClickAndWaitAsync(new ClickAction(target, Slow: true, Fast: true,
                        Right: true, StillWanted: SlotStillValid), token))
                {
                    _unconfirmedPotions.TryRemove(key, out _);
                    // The shop's window still settling after the sale (2026-12-16 22:58): not given up at the first click.
                    if (await TryAgain("dükkândaki yerine tıklanamadı"))
                        continue;
                    break;
                }
                slips = 0;
                // Bought: the bag shows more of it within a moment.
                int? observed = null;
                for (int wait = 0; wait < 12 && !(observed > before); wait++)
                {
                    await Task.Delay(250, token);
                    observed = Count();
                }
                if (observed is not int now || now <= before)
                {
                    pending = true;
                    _log("İksir alımı doğrulanamadı; stok değişene kadar bu iksir tekrar alınmayacak.");
                    break;
                }
                _unconfirmedPotions.TryRemove(key, out _);
                got += now - before;
                spent += (long)pack.Price * (now - before);
                have = now;
            }
            anySlip |= slipped;
            hpMissed |= need.Kind == "HP" && slipped && have < p.BuyPotionsBelow;
            if (got > 0)
            {
                bought.Add($"{got} {wanted} ({spent:N0} yang)");
                _couldntBuy.TryRemove(key, out _);
            }
            else if (!pending && have < full * TopUpShare)
            {
                // Remembered: no trip for this one alone for a while (the loop of 2026-12-01).
                bool told = _couldntBuy.ContainsKey(key);
                // A slip is tried again soon; not sold or not enough yang: in an hour.
                _couldntBuy[key] = (slipped ? DateTime.Now - CouldntBuyFor + SlipRetry : DateTime.Now, World?.Progress?.Yang ?? 0);
                if (slipped)
                    _log($"🧪 {wanted} alınamadı ({why}); {SlipRetry.TotalMinutes:0} dakika sonra yeniden denenecek.");
                else if (!told)
                    _log($"🧪 {wanted} alınamadı ({(why.Length > 0 ? why : "dükkânda yok, yang yetmiyor ya da çanta dolu")}); " +
                         $"{CouldntBuyFor.TotalMinutes:0} dakika sadece bunun için dükkâna gidilmeyecek (yang artarsa daha önce).");
            }
            // Every potion of this kind (what was bought goes to the key when the one there runs out).
            int? Count() => World?.Progress is { } now ? KindCount(now, need.Kind) : null;
        }
        if (!anySlip)
            _potionsBoughtAt = DateTime.Now;
        return string.Join(", ", bought);
    }
}
