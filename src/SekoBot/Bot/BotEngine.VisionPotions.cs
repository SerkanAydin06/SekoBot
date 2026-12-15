using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: the potions by the picture — counted on the inventory's pages, a potion key's empty quick slot filled
/// from the bag (<see cref="VisionPotions"/>), a trip to the seller when they run low and bought there
/// (<see cref="VisionSell"/>).
/// </summary>
internal sealed partial class BotEngine
{
    private VisionPotions? _visionPotions;
    private VisionPotions Potions => _visionPotions ??= new VisionPotions(() => Profile, _log, _pagesLocked);
    /// <summary>The quick slots last looked at, each kind's empty looks in a row, when one was last filled (or tried).</summary>
    private TimeSpan _quickLookedAt = TimeSpan.FromDays(-1);
    private readonly int[] _quickEmpty = new int[3];
    private readonly TimeSpan[] _refillTried = [TimeSpan.FromDays(-1), TimeSpan.FromDays(-1), TimeSpan.FromDays(-1)];
    /// <summary>What each potion key's slot showed at the last look (a key pressed with it there: one drunk).</summary>
    private readonly bool[] _onSlot = new bool[3];
    /// <summary>A slot empty this many looks in a row (a second each) before it is filled (a pointer over it a moment).</summary>
    private const int EmptyLooks = 3;
    /// <summary>After a refill that found none, not tried again before this long (the trip buys more).</summary>
    private static readonly TimeSpan RefillAgainAfter = TimeSpan.FromMinutes(3);
    /// <summary>A potion couldn't be bought at the shop: no trip for it alone before this long.</summary>
    private readonly TimeSpan[] _couldntBuyAt = [TimeSpan.FromDays(-1), TimeSpan.FromDays(-1), TimeSpan.FromDays(-1)];

    /// <summary>The potions left by the picture (null: not counted yet).</summary>
    public (int? Hp, int? Mp) VisionPotionsLeft => _visionPotions is { } v ? (v.Left(PotionKind.Hp), v.Left(PotionKind.Mp)) : (null, null);

    private void ResetVisionPotions()
    {
        _visionPotions?.Reset();
        _visionPotions = null;
        Array.Clear(_quickEmpty);
        Array.Clear(_onSlot);
        Array.Fill(_refillTried, TimeSpan.FromDays(-1));
    }

    /// <summary>The potion keys: each kind with its quick slot (null: not on keys 1–5).</summary>
    private static IEnumerable<(PotionKind Kind, int Slot)> PotionSlots(BotProfile p)
    {
        if (VisionPotions.SlotOf(p.Keys.HpPotion) is int hp)
            yield return (PotionKind.Hp, hp);
        if (VisionPotions.SlotOf(p.Keys.MpPotion) is int mp)
            yield return (PotionKind.Mp, mp);
    }

    /// <summary>A potion key pressed by the brain: drunk if the potion was on its slot.</summary>
    private void PotionKeyPressed(Keys key, BotProfile p)
    {
        if (key == p.Keys.HpPotion && _onSlot[(int)PotionKind.Hp])
            Potions.Drunk(PotionKind.Hp);
        else if (key == p.Keys.MpPotion && _onSlot[(int)PotionKind.Mp])
            Potions.Drunk(PotionKind.Mp);
    }

    /// <summary>
    /// The potion keys' quick slots looked at each second; one empty a few looks in a row: filled from the bag (true:
    /// busy with it, the brain waits). Hit meanwhile it goes on (the potions are what keeps the character up).
    /// </summary>
    private bool PotionSlotTick(Frame frame, TimeSpan now, VisionBrain brain, bool blurred)
    {
        var p = Profile;
        if (_visionPotions is { Active: true } busy)
        {
            Enqueue(busy.Tick(frame, now));
            if (!busy.Active && busy.FoundNone)
                _sellNext = TimeSpan.Zero; // out of them: the trip may go at once
            return busy.Active;
        }
        if (now - _quickLookedAt < TimeSpan.FromSeconds(1) || blurred)
            return false;
        _quickLookedAt = now;
        foreach (var (kind, slot) in PotionSlots(p))
        {
            bool on = ScreenPotions.Quick(frame, slot) == kind;
            _onSlot[(int)kind] = on;
            _quickEmpty[(int)kind] = on ? 0 : _quickEmpty[(int)kind] + 1;
        }
        if (brain.Dead || brain.Looking || brain.Picking || SlotRefillHeld(_sellTrip) || _mapLook != MapLook.None || brain.Starting != VisionBrain.StartStep.Done)
            return false;
        foreach (var (kind, slot) in PotionSlots(p))
        {
            if (_quickEmpty[(int)kind] < EmptyLooks || now - _refillTried[(int)kind] < RefillAgainAfter)
                continue;
            // An MP potion only once the character drinks them (the slot may be left empty on purpose).
            if (kind == PotionKind.Mp && !Potions.MpUsed && Potions.Left(PotionKind.Mp) is null or 0)
                continue;
            _refillTried[(int)kind] = now;
            _quickEmpty[(int)kind] = 0;
            var release = new List<BotAction>();
            brain.Pause(release);
            Enqueue(release);
            Potions.Start(now, kind, slot, ScreenInventory.Open(frame));
            Enqueue(Potions.Tick(frame, now));
            return true;
        }
        return false;
    }

    /// <summary>At the shop no slot is filled (its window open); once ready to go back it is (before the way back).</summary>
    internal static bool SlotRefillHeld(SellTrip trip) => trip == SellTrip.Selling;
    /// <summary>Waited at the seller with a slot seen empty: the slot looked at enough times to be filled there.</summary>
    private static readonly TimeSpan ReadySlotLook = TimeSpan.FromSeconds(3.5);

    /// <summary>The potions wanted at the shop: each kind used (or out) under the share of the target, how many there are.</summary>
    internal List<(PotionKind Kind, int Size, int Have, int Want)> VisionPotionNeeds(bool topUp)
    {
        var p = Profile;
        var needs = new List<(PotionKind, int, int, int)>();
        // Bought whenever short (the user's flow: "pot eksik ise pot alacak"), the setting's limits used; "İksir al" off: none.
        if (!p.BuyPotions || _visionPotions is not { } potions)
            return needs;
        foreach (var (kind, _) in PotionSlots(p))
        {
            if (potions.Left(kind) is not int have)
                continue;
            // MP only once the character drinks them (its slot may be left empty on purpose); HP always.
            if (kind == PotionKind.Mp && !potions.MpUsed && have > 0)
                continue;
            int want = Math.Max(1, p.BuyPotionsUpTo);
            // At the seller anyway: filled up to the number set (the user: "Pot 500 e tamamla dediysek 500e tamamlasın").
            if (have < (topUp ? want : p.BuyPotionsBelow))
                needs.Add((kind, kind == PotionKind.Hp ? p.BuyHpPotionSize : p.BuyMpPotionSize, have, want));
        }
        return needs;
    }

    /// <summary>A potion bought whose number isn't known (a page not counted for sure): counted at the shop first.</summary>
    internal bool VisionPotionsUnknown()
    {
        var p = Profile;
        if (!p.BuyPotions || _visionPotions is not { } potions)
            return false;
        foreach (var (kind, _) in PotionSlots(p))
            if ((kind == PotionKind.Hp || potions.MpUsed) && potions.Left(kind) == null)
                return true;
        return false;
    }

    /// <summary>Running low on a potion bought lately (not failed at the shop within the hour): a trip is due.</summary>
    private string? PotionTripWhy(TimeSpan now)
    {
        foreach (var (kind, _, have, _) in VisionPotionNeeds(topUp: false))
            if (now - _couldntBuyAt[(int)kind] >= CouldntBuyFor)
                return $"{VisionPotions.Name(kind)} azaldı ({have} kaldı)";
        return null;
    }

    /// <summary>The shop couldn't sell a potion (no yang, the bag full, not sold there): no trip for it alone a while.</summary>
    private void CouldntBuyVision(PotionKind kind, TimeSpan now) => _couldntBuyAt[(int)kind] = now;
}
