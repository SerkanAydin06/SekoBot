using SekoBot.Config;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// BELLEK mode: the important items seen on the ground (event items, chests, books…) and where they lie, kept after they are
/// out of sight, so the bot goes back for them when the fight is over (the user: "etkinlik eşyalarını kesinlikle kaçırmamak
/// lazım"). Forgotten when picked up, when not there any more, or after <see cref="KeepFor"/>.
/// </summary>
internal sealed class PreciousDrops
{
    internal static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(6), GoneAfter = TimeSpan.FromSeconds(2);
    /// <summary>Gone back for from this far at most (world units, 60 m).</summary>
    internal const double Reach = 6000;
    /// <summary>This near (world units, 12 m) an item still there is surely in the game's list.</summary>
    internal const double SureRange = 1200;

    private sealed class Kept
    {
        public required GroundItem Item;
        public TimeSpan SeenAt;
        public TimeSpan? MissingSince;
    }

    private readonly Dictionary<long, Kept> _kept = [];
    private string _map = "";

    /// <summary>An item not to miss: an event's, or a reward (chest, book…), unless the user ticked it away.</summary>
    internal static bool Important(GroundItem item, BotProfile p) =>
        item.Vnum > 1 && !p.LootSkip.Contains(item.Vnum) && !p.LootThrow.Contains(item.Vnum) && BotEngine.AlwaysLoot(item.Vnum, p)
        && (Array.IndexOf(Loot.AllEventItems, item.Vnum) >= 0 || Loot.IsReward(item.Vnum));

    public void Clear() => _kept.Clear();

    public void See(WorldSnapshot world, BotProfile p, TimeSpan now, Vec3? dump = null)
    {
        if (world.MapName != _map)
        {
            _kept.Clear();
            _map = world.MapName;
        }
        if (world.Drops is not { } drops)
            return;
        foreach (var item in drops)
            if (item.Takeable != false && Important(item, p) && !(dump is Vec3 at && item.Position.DistanceXY(at) <= BotEngine.DumpRange))
                _kept[item.Id] = new Kept { Item = item, SeenAt = now };
        var there = drops.Select(d => d.Id).ToHashSet();
        foreach (var (id, kept) in _kept.ToList())
        {
            if (now - kept.SeenAt > KeepFor)
                _kept.Remove(id);
            else if (there.Contains(id) || kept.Item.Position.DistanceXY(world.Player) > SureRange)
                kept.MissingSince = null;
            else if (now - (kept.MissingSince ??= now) >= GoneAfter)
                _kept.Remove(id); // picked up, or gone
        }
    }

    /// <summary>The items further than <paramref name="from"/> (nearer ones in the game's list are gone for anyway), and
    /// the nearer ones not seen right now, nearest first.</summary>
    public IReadOnlyList<GroundItem> Far(WorldSnapshot world, double from)
    {
        var there = (world.Drops ?? []).Select(d => d.Id).ToHashSet();
        return [.. _kept.Values.Select(k => k.Item)
            .Where(i => i.Position.DistanceXY(world.Player) is var d && (d > from || !there.Contains(i.Id)) && d <= Reach
                && world.Progress?.Fits(i.Vnum) != false)
            .OrderBy(i => i.Position.DistanceXY(world.Player))];
    }
}
