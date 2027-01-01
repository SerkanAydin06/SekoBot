using SekoBot.Config;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// Too little yang for potions: weapons and armour worth selling are picked up too, whatever class they are for, until
/// there is enough. Measured 2027-01-01 on a level 13: a mob gives ~5 yang, and in three hours about a hundred items worth
/// 300–1 600 yang each were left lying (not its class, or under "en az … yang") while the potions couldn't be paid.
/// What the user ticked "Alma" or "At" stays that way.
/// </summary>
internal sealed partial class BotEngine
{
    /// <summary>Worth a few steps and a slot of the bag (the shop pays this much): ten HP potions.</summary>
    internal const int SellLootFrom = 300;
    /// <summary>With fewer free slots than this only what the user's own choices take.</summary>
    internal const int SellLootRoom = 15;
    /// <summary>Short of yang: not enough to have this many of each potion (or the user's own, smaller target).</summary>
    internal const int SellLootPotions = 300;

    private bool _sellLoot;
    private TimeSpan _sellLootLookedAt = TimeSpan.FromDays(-1);

    /// <summary>A weapon or armour the shop pays well enough for, not ruled out by the user.</summary>
    internal static bool WorthSelling(int vnum, BotProfile profile) =>
        !profile.LootSkip.Contains(vnum) && !profile.LootThrow.Contains(vnum)
        && Loot.KindOf(vnum) == LootKind.Equipment && ItemBook.Get(vnum) is { Gold: > 0 } info
        && info.Sell >= SellLootFrom && !KeptTypes.Contains(info.Type) && !info.Anti.Contains("ANTI_SELL", StringComparison.Ordinal);

    /// <summary>Whether to go for this item on the ground: by the user's choices, or to sell it while yang is short.</summary>
    internal static bool Takes(GroundItem item, WorldSnapshot world, BotProfile profile) =>
        WantedLoot(item, profile, world.Progress?.FreeSlots())
        || world.SellLoot && world.Progress?.FreeSlots() >= SellLootRoom && WorthSelling(item.Vnum, profile);

    /// <summary>What having <see cref="SellLootPotions"/> of each would still cost.</summary>
    internal static long PotionsCost(int hp, int mp, int upTo, long hpPrice, long mpPrice)
    {
        int want = Math.Min(SellLootPotions, upTo);
        return Math.Max(0, want - hp) * hpPrice + Math.Max(0, want - mp) * mpPrice;
    }

    /// <summary>
    /// Too little yang for the potions. Once short, a quarter more than they cost ends it: right at the line every potion drunk
    /// turned it round (2027-01-01 18:07: four times in 25 s), and what was picked up to sell was junk to throw in between.
    /// </summary>
    internal static bool YangShort(bool was, long have, long cost) => have < (was ? cost + cost / 4 : cost);

    private bool SellLootNow(WorldSnapshot world, TimeSpan now)
    {
        var p = Profile;
        if (!BotRunning || !p.BuyPotions || !p.SellToNpc)
            return _sellLoot = false;
        if (now - _sellLootLookedAt < TimeSpan.FromSeconds(5) || !BagRead(world))
            return _sellLoot;
        _sellLootLookedAt = now;
        int hp = KindCount(world.Progress!, "HP"), mp = KindCount(world.Progress!, "MP");
        long cost = PotionsCost(hp, mp, p.BuyPotionsUpTo, PlanKind(new("HP", 0, hp, 0), p, null).Price, PlanKind(new("MP", 0, mp, 0), p, null).Price);
        bool tooLittle = PotionShop(world) != null && YangShort(_sellLoot, SpareYang(world, p) + SaleValue(world, p), cost);
        if (tooLittle != _sellLoot)
            _log(tooLittle ? $"💰 İksir için yang yetmiyor: yerdeki {SellLootFrom} yang ve üstü silah / zırhlar da satmak için toplanıyor."
                        : "💰 İksir için yang yetiyor; yerden yalnız ayarlardaki eşyalar toplanıyor.");
        return _sellLoot = tooLittle;
    }
}
