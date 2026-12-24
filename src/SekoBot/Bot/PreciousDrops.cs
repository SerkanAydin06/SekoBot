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

    /// <summary>Weapons and armour picked up for their price are noted from this near (world units, 15 m).</summary>
    internal const double ValuableRange = 1500;
    /// <summary>Last seen with the character this near (world units, 2 m) and gone then: picked up.</summary>
    internal const double TakenRange = 200;
    /// <summary>Last seen from this near (5 m) and not there now: just picked up, not walked back to.</summary>
    internal const double PickedRange = 500;

    private sealed class Kept
    {
        public required GroundItem Item;
        public bool Valuable;
        public double LastAway;
        public string Why = "";
        public TimeSpan SeenAt;
        /// <summary>Looked for within <see cref="SureRange"/> and not there: since when just now, and for how long in all (not
        /// started again by a step back out of the range).</summary>
        public TimeSpan? MissingSince;
        public TimeSpan Missing;
        /// <summary>Someone else's just now: standing over it gets nothing.</summary>
        public bool NotOurs;
    }

    private readonly Dictionary<long, Kept> _kept = [];
    private string _map = "";

    /// <summary>An item not to miss: an event's, or a reward (chest, book…), unless the user ticked it away.</summary>
    internal static bool Important(GroundItem item, BotProfile p) =>
        item.Vnum > 1 && !p.LootSkip.Contains(item.Vnum) && !p.LootThrow.Contains(item.Vnum) && BotEngine.AlwaysLoot(item.Vnum, p)
        && (Array.IndexOf(Loot.AllEventItems, item.Vnum) >= 0 || Loot.IsReward(item.Vnum));

    /// <summary>A weapon or armour wanted for its price ("en az … yang"): gone back for after the fight, never in the middle of it.</summary>
    internal static bool Valuable(GroundItem item, BotProfile p) =>
        item.Vnum > 1 && p.LootEquipmentMinGold > 0 && item.Kind == LootKind.Equipment && ItemBook.Get(item.Vnum)?.Sell >= p.LootEquipmentMinGold
        && !BotEngine.AlwaysLoot(item.Vnum, p) && BotEngine.WantedLoot(item, p);

    private readonly HashSet<string> _told = [];
    private readonly List<string> _notes = [];

    /// <summary>What is to be told in the log about them since the last call.</summary>
    public IReadOnlyList<string> TakeNotes()
    {
        if (_notes.Count == 0)
            return [];
        string[] notes = [.. _notes];
        _notes.Clear();
        return notes;
    }

    // The game makes a new object for an item when we come back near it: told once per item and place.
    private void Tell(string kind, GroundItem item, string text)
    {
        if (_told.Count > 500)
            _told.Clear();
        if (_told.Add($"{kind}:{item.Vnum}:{Math.Round(item.Position.X / 200)}:{Math.Round(item.Position.Y / 200)}"))
            _notes.Add(text);
    }

    /// <summary>An item seen is gone from the ground: got (false) or not (true); null: nobody asks.</summary>
    public Action<GroundItem, bool>? Ended { get; set; }

    public void Clear() => _kept.Clear();

    public void See(WorldSnapshot world, BotProfile p, TimeSpan now, Vec3? dump = null, string why = "")
    {
        if (world.MapName != _map)
        {
            _kept.Clear();
            _map = world.MapName;
        }
        if (world.Drops is not { } drops)
            return;
        foreach (var item in drops)
        {
            if (BotEngine.Dumped(item, p, dump))
                continue;
            double away = item.Position.DistanceXY(world.Player);
            bool known = _kept.TryGetValue(item.Id, out var before);
            bool valuable = Valuable(item, p) && (known || away <= ValuableRange);
            if (!valuable && !Important(item, p))
                continue;
            if (item.Takeable == false)
            {
                if (before != null)
                    (before.NotOurs, before.SeenAt) = (true, now);
                if (valuable)
                    Tell("sahipli", item, $"💎 Yerde: {ItemBook.NameOf(item.Vnum)} ({away / 100:0} m) — başkasının; sahipliği bitince alınacak.");
                continue;
            }
            // The same item under a new number (we were away and came back).
            foreach (var old in _kept.Where(k => k.Key != item.Id && k.Value.Item.Vnum == item.Vnum && k.Value.Item.Position.DistanceXY(item.Position) <= 50
                                                 && drops.All(d => d.Id != k.Key)).Select(k => k.Key).ToList())
                _kept.Remove(old);
            bool fits = world.Progress?.Fits(item.Vnum) != false;
            if (valuable && !known)
                Tell("düştü", item, $"💎 Yere düştü: {ItemBook.NameOf(item.Vnum)} ({away / 100:0} m, {ItemBook.Get(item.Vnum)?.Sell:N0} yang) — " +
                                    (fits ? "alınacak." : "çantada ona yer yok, alınamıyor."));
            _kept[item.Id] = new Kept { Item = item, SeenAt = now, Valuable = valuable, LastAway = away, Why = !fits ? "çantada ona yer yoktu" : why.Length > 0 ? why : before?.Why ?? "" };
        }
        var there = drops.Select(d => d.Id).ToHashSet();
        foreach (var (id, kept) in _kept.ToList())
        {
            if (now - kept.SeenAt > KeepFor)
            {
                _kept.Remove(id);
                Missed(kept, "6 dakika içinde yerine dönülemedi");
            }
            else if (there.Contains(id))
                (kept.MissingSince, kept.Missing) = (null, TimeSpan.Zero);
            else if (kept.Item.Position.DistanceXY(world.Player) > SureRange)
                kept.MissingSince = null;
            else if ((kept.Missing += now - (kept.MissingSince ?? now)) < GoneAfter)
                kept.MissingSince = now;
            else
            {
                _kept.Remove(id); // picked up, or gone
                if (kept.LastAway > TakenRange)
                    Missed(kept, "artık yerde yok");
                else
                    Ended?.Invoke(kept.Item, false);
            }
        }
    }

    private void Missed(Kept kept, string what)
    {
        // Someone else's isn't one we lost.
        if (!kept.NotOurs)
            Ended?.Invoke(kept.Item, true);
        // The important ones too (2026-12-20: a chest 26 m away was never mentioned again: someone else's, or missed?).
        string why = kept.NotOurs ? " (başkasınındı)"
            : $" ({PickProbe.Words(kept.Item)}; son görüldüğünde {kept.LastAway / 100:0} m{(kept.Why.Length > 0 ? $"; son sebep: {kept.Why}" : "")})";
        Tell("kaçtı", kept.Item, $"{(kept.Valuable ? "💎" : "⭐")} Alınamadı: {ItemBook.NameOf(kept.Item.Vnum)} — {what}{why}.");
    }

    /// <summary>The items further than <paramref name="from"/> (nearer ones in the game's list are gone for anyway), and
    /// the nearer ones not seen right now: the important ones first, then the nearest. A valuable one is given as soon as
    /// it isn't one of those gone for anyway (<paramref name="near"/>).</summary>
    public IReadOnlyList<(GroundItem Item, bool Valuable)> Far(WorldSnapshot world, double from, Func<GroundItem, bool>? near = null)
    {
        var there = (world.Drops ?? []).Select(d => d.Id).ToHashSet();
        return [.. _kept.Values
            // Near it and not in the game's list: it was picked up (2026-12-20: after nearly every event item the bot went
            // back to the empty place and stood there for 2 s, the user: "eşyaya yaklaşıp duruyor öyle").
            .Where(k => !k.NotOurs && (k.MissingSince == null || k.LastAway > PickedRange) && k.Item.Position.DistanceXY(world.Player) is var d && d <= Reach
                && (!there.Contains(k.Item.Id) || (k.Valuable ? near?.Invoke(k.Item) != true : d > from))
                && world.Progress?.Fits(k.Item.Vnum) != false)
            .OrderBy(k => k.Valuable).ThenBy(k => k.Item.Position.DistanceXY(world.Player))
            .Select(k => (k.Item, k.Valuable))];
    }
}
