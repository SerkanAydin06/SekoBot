using SekoBot.Config;
using SekoBot.Memory;

namespace SekoBot.Bot;

internal sealed partial class BotEngine
{
    private readonly BonusWatch _bonus = new();

    /// <summary>The bonuses on now, for the panels (null: not farming from memory, or not read yet).</summary>
    public BonusNow? Bonus => BotRunning && !Profile.ScreenPlay ? _bonus.Now : null;

    private void BonusTick(WorldSnapshot world, BotProfile profile, TimeSpan now)
    {
        // While dead or loading, the bag and the effects say nothing sure.
        if (world.Dead || world.Progress is not { Inventory.Count: > 0 } progress)
            return;
        int? slot = progress.QuickSlotVnum(5);
        if (slot is int item && ItemBook.Get(item)?.SubType.Contains("POTION", StringComparison.Ordinal) == true)
            slot = null;
        foreach (string text in _bonus.Tick(now, world.Effects, slot, vnum => progress.Inventory.Where(i => i.Vnum == vnum).Sum(i => Math.Max(1, i.Count)), ItemBook.NameOf))
        {
            _log(text);
            if (profile.NotifyBonus)
                Notify($"{CharacterName}: {text}");
        }
    }
}
