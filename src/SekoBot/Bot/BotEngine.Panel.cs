using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>What the side panel shows of the bag and the market (read only, nothing done).</summary>
internal sealed partial class BotEngine
{
    /// <summary>A bag slot as the panel colours it.</summary>
    /// <summary>A bag slot on the side panel: empty, kept, to be sold, to be thrown; GÖRÜNTÜ mode: picked by the bot
    /// (<see cref="Kept"/> there: the user's own).</summary>
    public enum SlotKind : byte { Empty, Kept, Sell, Throw, Bot }

    /// <summary>
    /// The bag slot by slot (from the first bag slot to the last usable one): kept, to be sold at a market NPC, to be thrown
    /// (sold too when at a shop); a tall item's lower slot as the item. Null when the bag isn't read.
    /// </summary>
    public (SlotKind[] Slots, int Sell, int Throw, (string? Name, int Count, long? Price, bool Sure, bool Tall)[] Items)? BagView()
    {
        if (World?.Progress is not { InventoryEnd: >= CharacterProgress.FirstBagSlot } bag)
            return null;
        var profile = Profile;
        var picked = BotPicked;
        var looted = BotLooted;
        var slots = new SlotKind[bag.InventoryEnd - CharacterProgress.FirstBagSlot + 1];
        var items = new (string? Name, int Count, long? Price, bool Sure, bool Tall)[slots.Length];
        int sell = 0, toThrow = 0;
        foreach (var item in bag.Inventory)
        {
            if (item.Slot < CharacterProgress.FirstBagSlot || item.Slot > bag.InventoryEnd || item.Count <= 0)
                continue;
            var kind = ShouldThrow(item, profile, picked) ? SlotKind.Throw
                : profile.SellToNpc && ShouldSell(item, profile, looted) ? SlotKind.Sell : SlotKind.Kept;
            if (kind == SlotKind.Throw) toThrow++;
            if (kind == SlotKind.Sell) sell++;
            slots[item.Slot - CharacterProgress.FirstBagSlot] = kind;
            var info = ItemBook.Get(item.Vnum);
            items[item.Slot - CharacterProgress.FirstBagSlot] = (ItemBook.NameOf(item.Vnum) is { Length: > 0 } called ? called : null, item.Count, info is { Sell: > 0 } ? info.Sell : null, true, false);
            int below = item.Slot + CharacterProgress.Columns;
            if (CharacterProgress.TwoSlots(item.Vnum) && below <= bag.InventoryEnd && slots[below - CharacterProgress.FirstBagSlot] == SlotKind.Empty)
            {
                slots[below - CharacterProgress.FirstBagSlot] = kind;
                items[item.Slot - CharacterProgress.FirstBagSlot].Tall = true;
                items[below - CharacterProgress.FirstBagSlot] = items[item.Slot - CharacterProgress.FirstBagSlot] with { Tall = false };
            }
        }
        return (slots, sell, toThrow, items);
    }

    /// <summary>While the bot runs: how far (metres) the character is from the farm area's middle, and the area's edge
    /// (the leash, metres; 0: no edge). Null when no area is known.</summary>
    public (double Metres, double Leash)? AreaDistance =>
        BotRunning && World is { MapName.Length: > 0 } world && (_botHome ?? _farmSpot) is Vec3 home
            ? (home.DistanceXY(world.Player) / 100, Profile.LeashMeters)
            : null;

    /// <summary>Where the bot farms and the mobs it sees there (memory mode; null: not farming).</summary>
    public PlaceNote? PlaceNow()
    {
        if (!BotRunning || Profile.ScreenPlay || World is not { MapName.Length: > 0 } world || IsLoginScreen(world.MapName) || (_botHome ?? _farmSpot) is not Vec3 home)
            return null;
        // Named by its mobs only from there (on the way to the shop others are seen).
        string mobs = home.DistanceXY(world.Player) > 3000 ? "" : FarmPlaces.Most(world.Mobs.Where(m => !m.IsMetin && m.Position.DistanceXY(home) <= 3000).Select(m => m.Name));
        return new PlaceNote(world.MapName, (int)Math.Round(home.X / 100), (int)Math.Round(home.Y / 100), mobs);
    }

    /// <summary>When the last market sale was done (null: not this run).</summary>
    public DateTime? LastShopVisit { get; private set; }

    /// <summary>Potions are short but the yang to spend is under what a trip needs.</summary>
    public bool PotionYangShort =>
        Profile.BuyPotions && World is { } world && world.Progress != null && PotionNeeds(world, Profile).Count > 0 &&
        SpareYang(world, Profile) < MinPotionYang;

    /// <summary>The bag nearly full with nothing to throw or sell: the bot only takes yang and stacks from now on.</summary>
    public bool BagStuck =>
        World is { } world && BagTight(world) && !HasThrowables(world, Profile) && !CanSellNear(world, Profile);
}
