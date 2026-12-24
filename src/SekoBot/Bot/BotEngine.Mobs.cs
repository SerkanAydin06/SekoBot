using System.Text;
using SekoBot.Config;
using SekoBot.Memory;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// Mobs from memory: every living, attackable mob of the game world (see <see cref="GameWorldReader"/>),
/// put on the screen with the game camera, so the bot sees every mob, also those without a name shown.
/// </summary>
internal sealed partial class BotEngine
{
    /// <summary>What the bot sees on screen from memory: the mobs it may go for (nearest to us
    /// first), the ones to go for first, and the items close by. Null when the camera can't be read.</summary>
    /// <param name="avoid">Where items were just thrown away: its items aren't picked up and its
    /// mobs aren't gone for (only those attacking us), so the bot doesn't take the junk back.</param>
    /// <param name="others">Mobs other players are fighting (see <see cref="OthersMobs"/>): only fought when after us.</param>
    internal static (List<Point> Mobs, List<Point> Priority, List<GroundSpot> Drops, List<Point> Attackers, List<TargetInfo> Targets, List<Point> Junk)? MemoryView(
        WorldSnapshot? world, BotProfile profile, int width, int height, Vec3? avoid = null, bool fit = false,
        IReadOnlySet<int>? others = null)
    {
        if (world?.Camera is not CameraView camera)
            return null;
        bool AtDump(Vec3 at) => avoid is Vec3 dump && at.DistanceXY(dump) <= DumpRange;
        var mobs = new List<Point>();
        var attackers = new List<Point>();
        var metins = new List<Point>();
        var found = new List<(WorldMob Mob, Point Spot)>();
        foreach (var seenMob in world.ByDistance)
        {
            // The game keeps "after us" on a mob that stays far away (seen: a boar 20 m off, full HP,
            // never coming: the bot walked out of its area to it). Only one close by really attacks.
            var mob = seenMob.AttacksMe && seenMob.Position.DistanceXY(world.Player) > AttackerRange
                ? seenMob with { AttacksMe = false } : seenMob;
            if (!Wanted(mob, profile, world.Level, fit) || !mob.AttacksMe && (AtDump(mob.Position) || others?.Contains(mob.Id) == true))
                continue;
            var onScreen = camera.ToScreen(mob.Position, width, height) is PointF p && OnPlayfield(p, width, height) ? p : (PointF?)null;
            if (onScreen is PointF seen)
            {
                var spot = Point.Round(seen);
                mobs.Add(spot);
                if (mob.AttacksMe)
                    attackers.Add(spot);
                if (mob.IsMetin && profile.Metins == MetinMode.Prefer)
                    metins.Add(spot);
                found.Add((mob, spot));
            }
            else if (mob.Position.DistanceXY(world.Player) <= OffScreenRange)
            {
                // Known from memory but off the screen (the camera shows only ~10 m around):
                // still a target, walked to in its direction.
                found.Add((mob, OffScreenSpot(camera, world.Player, mob.Position, width, height)));
            }
        }
        var drops = new List<GroundSpot>();
        if (profile.PickUpDrops)
            // What can't go into the bag any more isn't walked to (a full bag: only yang and items adding to a stack),
            // nor what is someone else's still (the game says whose; it is gone for once it is free).
            foreach (var item in (world.Drops ?? []).Where(d => WantedLoot(d, profile, world.Progress?.FreeSlots()) && d.Takeable != false && world.Progress?.Fits(d.Vnum) != false && !Dumped(d, profile, avoid))
                         .OrderBy(d => d.Position.DistanceXY(world.Player)))
            {
                double away = item.Position.DistanceXY(world.Player);
                // A special item ("Topla", e.g. an event card) is gone for from further away, also
                // off the screen (seen: a card 9 m off left behind while fighting).
                if (AlwaysLoot(item.Vnum, profile) && away <= Math.Max(profile.DropRangeMetres * 100, SpecialDropRange))
                    drops.Add(new GroundSpot(item.Id,
                        camera.ToScreen(item.Position, width, height) is PointF onScreen && OnPlayfield(onScreen, width, height)
                            ? Point.Round(onScreen)
                            : OffScreenSpot(camera, world.Player, item.Position, width, height), Special: true, At: item.Position, Name: ItemBook.NameOf(item.Vnum)));
                else if (away <= profile.DropRangeMetres * 100 &&
                         camera.ToScreen(item.Position, width, height) is PointF p && OnPlayfield(p, width, height))
                    drops.Add(new GroundSpot(item.Id, Point.Round(p), At: item.Position, Name: ItemBook.NameOf(item.Vnum), Valuable: PreciousDrops.Valuable(item, profile)));
            }
        // An event's items before everything (the user: "toplanacak en önemli şey etkinlik malzemeleri"), then the other
        // special ones, then the weapons and armour worth their price; the nearest first in each.
        var events = (world.Drops ?? []).Where(d => Array.IndexOf(Loot.AllEventItems, d.Vnum) >= 0).Select(d => d.Id).ToHashSet();
        drops = [.. drops.OrderByDescending(d => d.Special && events.Contains(d.Id)).ThenByDescending(d => d.Special).ThenByDescending(d => d.Valuable)];
        // The items not wanted, close by: the pickup key takes the closest item, so it is pressed
        // only when a wanted one is closer than these.
        var junk = new List<Point>();
        if (profile.PickUpDrops)
            foreach (var item in world.Drops ?? [])
                if (IsJunk(item, world, profile, avoid) &&
                    item.Position.DistanceXY(world.Player) <= profile.DropRangeMetres * 100 + 300 &&
                    camera.ToScreen(item.Position, width, height) is PointF j)
                    junk.Add(Point.Round(j));
        // Metin stones set to "first" come before everything, also before mobs attacking us
        // (those stand around the stone and get hit too).
        var priority = metins.Count > 0 ? metins : profile.AttackersFirst ? attackers : [];
        // The character hits from AttackDistance between the centres (measured in the game: hits at
        // 70–145 with a reach of 130); a bigger body (a Metin stone) can be hit from further away.
        double attackDistance = world.AttackDistance > 0 ? world.AttackDistance : 130;
        bool preferMetins = profile.Metins == MetinMode.Prefer && found.Any(f => f.Mob.IsMetin);
        var groups = SpawnGroups(found.Select(f => f.Mob).ToList());
        var targets = found.Select(f => new TargetInfo(f.Mob.Id, f.Spot, f.Mob.Position.DistanceXY(world.Player),
                attackDistance + Math.Max(0, f.Mob.Radius - 40), f.Mob.Exp, f.Mob.Hp, f.Mob.MaxHp, f.Mob.DamageMax,
                preferMetins ? f.Mob.IsMetin : profile.AttackersFirst && f.Mob.AttacksMe,
                f.Mob.AttacksMe, groups.GetValueOrDefault(f.Mob.Id), f.Mob.Position, f.Mob.Ranged))
            .ToList();
        return (mobs, priority, drops, attackers, targets, junk);
    }

    /// <summary>A player's body (world units; about a mob's).</summary>
    internal const double PlayerRadius = 40;

    /// <summary>The mobs (also the ones not hunted) and players near enough to matter for the next steps.</summary>
    internal static IReadOnlyList<WorldBody> BodiesAround(WorldSnapshot? world)
    {
        if (world == null)
            return [];
        double look = Steering.Look + 300;
        int i = 0;
        return [.. world.Mobs.Where(m => m.Position.DistanceXY(world.Player) <= look)
                .Select(m => new WorldBody(m.Id, m.Position, Math.Clamp(m.Radius, 30, 200), Player: false, Asleep: !m.AttacksMe && !m.IsMetin)),
            .. (world.Players ?? []).Where(p => p.Name.Length > 0 && p.Position.DistanceXY(world.Player) is > 5 and var away && away <= look)
                .Select(p => new WorldBody(--i, p.Position, PlayerRadius, Player: true, Asleep: false))];
    }

    private readonly OthersMobs _othersMobs = new();
    private readonly PreciousDrops _precious = new();
    private readonly PickProbe _pickProbe = new();

    /// <summary>The important items seen before that lie further off than items are gone for (see <see cref="PreciousDrops"/>).</summary>
    private IReadOnlyList<GroundSpot> FarDrops(WorldSnapshot? world, BotProfile profile, int width, int height, TimeSpan now)
    {
        if (!BotRunning || !profile.PickUpDrops)
        {
            _precious.Clear();
            return [];
        }
        if (world?.Camera is not { } camera)
            return [];
        _precious.Ended = (item, missed) => MapEvents.Shared.Item(world.MapName, item.Position.X, item.Position.Y, ItemBook.NameOf(item.Vnum), missed, DateTime.Now);
        _precious.See(world, profile, now, DumpSpot(now), _brain.FarWait);
        _brain.FarWait = "bot başka bir iş yapıyordu";
        foreach (string note in _precious.TakeNotes())
            _log(note);
        // The ones MemoryView gives already (close by and on the screen).
        bool Near(GroundItem i) => i.Position.DistanceXY(world.Player) <= profile.DropRangeMetres * 100 &&
            camera.ToScreen(i.Position, width, height) is PointF p && OnPlayfield(p, width, height);
        return [.. _precious.Far(world, Math.Max(profile.DropRangeMetres * 100, SpecialDropRange), Near)
            .Select(f => new GroundSpot(f.Item.Id, OffScreenSpot(camera, world.Player, f.Item.Position, width, height), Special: !f.Valuable, At: f.Item.Position,
                Far: true, Name: ItemBook.NameOf(f.Item.Vnum), Valuable: f.Valuable))];
    }

    /// <summary>
    /// The spawn groups (the game spawns mobs in threes; hitting one brings the others). Seen in the
    /// game: a group's mobs get numbers next to each other and stand together, and the numbers are
    /// handed out in threes that all start at the same place (1877–79, 1880–82, 1883–85, … — the
    /// lowest of each three leaves the same remainder divided by 3). Two threes standing side by side
    /// (1886–88 next to 1889–91) are two groups, not one. So: mobs in the same three of numbers that
    /// stand within 10 m are one group, named by the lowest number; Metin stones have none. Where the
    /// threes start is worked out from the mobs themselves (the start that keeps most neighbours together).
    /// </summary>
    internal static Dictionary<int, int> SpawnGroups(IReadOnlyList<WorldMob> mobs)
    {
        var list = mobs.Where(m => !m.IsMetin).OrderBy(m => m.Id).ToList();
        // Neighbours: numbers at most 2 apart, standing within 10 m.
        var pairs = new List<(WorldMob A, WorldMob B)>();
        for (int i = 0; i < list.Count; i++)
        for (int j = i + 1; j < list.Count && list[j].Id - list[i].Id <= 2; j++)
            if (list[i].Position.DistanceXY(list[j].Position) <= 1000)
                pairs.Add((list[i], list[j]));
        static int Three(int id, int start) => (int)Math.Floor((id - start) / 3.0);
        int start = Enumerable.Range(0, 3).MaxBy(r => pairs.Sum(pair => Three(pair.A.Id, r) == Three(pair.B.Id, r) ? 1 : -1));

        var parent = list.ToDictionary(m => m.Id, m => m.Id);
        int Root(int id)
        {
            while (parent[id] != id)
                id = parent[id] = parent[parent[id]];
            return id;
        }
        foreach (var (a, b) in pairs)
            if (Three(a.Id, start) == Three(b.Id, start))
            {
                int ra = Root(a.Id), rb = Root(b.Id);
                if (ra != rb)
                    parent[Math.Max(ra, rb)] = Math.Min(ra, rb);
            }
        return parent.Keys.ToDictionary(id => id, Root);
    }

    /// <summary>Mobs this close (world units) are targets even when they're off the screen.</summary>
    internal const double OffScreenRange = 2500;
    /// <summary>A mob marked as after us counts as attacking only this close (world units, 12 m).</summary>
    internal const double AttackerRange = 1200;
    /// <summary>Special items ("Topla") are gone for from this far (world units; 15 m).</summary>
    internal const double SpecialDropRange = 1500;

    /// <summary>A point in the direction of an off-screen mob (from the screen centre), for walking to it.</summary>
    private static Point OffScreenSpot(CameraView camera, Vec3 player, Vec3 mob, int width, int height)
    {
        var (right, up) = camera.ToScreenDirection(mob.X - player.X, mob.Y - player.Y);
        double length = Math.Max(1e-6, Math.Sqrt(right * right + up * up));
        double reach = Math.Max(width, height); // well outside the screen
        return new Point((int)(width / 2.0 + right / length * reach), (int)(height / 2.0 - up / length * reach));
    }

    /// <summary>
    /// The character's skills that sit on a quick slot, with the key that uses them. Quick slots
    /// 1–5 are the number keys 1–5, slots 6–10 the skill keys (F1–F5); a skill on a slot is stored
    /// as −(100 + skill number).
    /// </summary>
    internal static List<SkillSlot> SkillKeys(WorldSnapshot? world, BotProfile profile)
    {
        var slots = new List<SkillSlot>();
        if (world?.Progress is not { } progress || world.Skills is not { Count: > 0 } skills)
            return slots;
        for (int i = 0; i < progress.QuickSlots.Count && i < 10; i++)
        {
            if (progress.QuickSlots[i] is not (< -100 and var value) || skills.FirstOrDefault(s => s.Id == -value - 100) is not { } skill)
                continue;
            Keys? key = i < 5 ? Keys.D1 + i : i - 5 < profile.Keys.Skills.Length ? profile.Keys.Skills[i - 5] : null;
            if (key is Keys k)
                slots.Add(new SkillSlot(k, skill.Name, skill.Kind, skill.Mana, skill.CooldownSec, skill.DurationSec,
                    skill.Distance, skill.Traits, skill.Level, world.SkillWaits is { } waits && i < waits.Count ? waits[i] : null));
        }
        return slots;
    }

    /// <summary>Learned skills that are on no quick slot key.</summary>
    internal static List<string> SkillsOffSlots(WorldSnapshot? world, BotProfile profile)
    {
        if (world?.Skills is not { Count: > 0 } skills)
            return [];
        var on = SkillKeys(world, profile).Select(s => s.Name).ToHashSet();
        return [.. skills.Where(s => !on.Contains(s.Name)).Select(s => s.Name)];
    }

    /// <summary>Whether to walk to this item (unknown items: yes, they may be anything). With <paramref name="freeSlots"/>
    /// known and few, weapons and armour only for their price, not to see their bonuses.</summary>
    internal static bool WantedLoot(GroundItem item, BotProfile profile, int? freeSlots = null) =>
        !profile.LootSkip.Contains(item.Vnum) && !profile.LootThrow.Contains(item.Vnum) && (AlwaysLoot(item.Vnum, profile) || item.Kind switch
    {
        LootKind.Yang => profile.LootYang,
        LootKind.Potion => profile.LootPotions,
        // Only what the character's class can wear (no daggers, fans or bells for a warrior).
        LootKind.Equipment => (!profile.LootOwnClass || Loot.FitsClass(item.Vnum)) && (profile.LootEquipment ||
                              MayCarryWantedBonus(item.Vnum, profile) ||
                              profile.LootEquipmentMinGold > 0 && ItemBook.Get(item.Vnum)?.Sell >= profile.LootEquipmentMinGold),
        LootKind.Other => profile.LootOther,
        _ => true,
    });

    /// <summary>What looking at bonuses brought per item (the tests use their own).</summary>
    internal static BonusTrials Trials { get; set; } = BonusTrials.Shared;

    /// <summary>What was learned about which bonuses come on which items (set when the bot starts; null: nothing known).</summary>
    internal static BonusBook? BonusKnowledge { get; set; }

    /// <summary>
    /// A weapon or armour on the ground that could have a bonus of the bonus list (its bonuses show
    /// only in the bag): with "EXP bonusu ≥ 10" only necklaces, shoes and shields are picked up — the
    /// groups EXP comes on — not every sword. Nothing known yet about the item or the bonus: picked up.
    /// </summary>
    /// <summary>An item on the ground the bot doesn't want (or one lying where items were thrown away).</summary>
    internal static bool IsJunk(GroundItem item, WorldSnapshot world, BotProfile profile, Vec3? dump) =>
        !IdlePotion(item, profile) && !(WantedLoot(item, profile, world.Progress?.FreeSlots()) && item.Takeable != false && world.Progress?.Fits(item.Vnum) != false) ||
        Dumped(item, profile, dump);

    /// <summary>A potion the user doesn't want gone for (2026-12-24: "boşuna zaman kaybetmeyelim"): walked round or left yang lying
    /// for it cost the time all the same; one that comes along joins the stack.</summary>
    internal static bool IdlePotion(GroundItem item, BotProfile profile) =>
        item.Kind == LootKind.Potion && !profile.LootThrow.Contains(item.Vnum) && !WantedLoot(item, profile);

    /// <summary>Lying where the bot just threw items away: one of them, most likely. Never so an important item or a weapon
    /// worth its price: those aren't thrown away (2026-12-20 08:10: no room for a Büyük Balta 2 m off, the junk thrown away
    /// right there to make room, and the axe then left as part of the pile).</summary>
    internal static bool Dumped(GroundItem item, BotProfile profile, Vec3? dump) =>
        (item.Thrown || dump is Vec3 at && item.Position.DistanceXY(at) <= DumpRange)
        && !PreciousDrops.Important(item, profile) && !PreciousDrops.Valuable(item, profile);

    /// <summary>The items near the character in the way the pickup key sees them; those of others aren't taken by it.</summary>
    internal static IReadOnlyList<GroundPick>? PicksNear(WorldSnapshot? world, BotProfile profile, Vec3? dump) =>
        // Several and all at place 0: the game's list couldn't be read.
        world?.Drops is not { } drops || drops.Count > 1 && drops.All(d => d.Order == 0) ? null
            : [.. drops.Where(d => d.Takeable != false && d.Position.DistanceXY(world.Player) <= 600)
                .Select(d => new GroundPick(d.Id, d.Position, d.Order, IsJunk(d, world, profile, dump), IdlePotion(d, profile)))];

    private static long? NearbyPickup(WorldSnapshot? world, BotProfile profile, Vec3? dump)
    {
        if (world?.Drops is not { Count: > 0 } drops) return null;
        var nearest = drops.MinBy(item => item.Position.DistanceXY(world.Player));
        return nearest.Position.DistanceXY(world.Player) <= Brain.JunkClearMetres * 100
            && !IsJunk(nearest, world, profile, dump) && !IdlePotion(nearest, profile) ? nearest.Id : null;
    }

    /// <summary>How far the closest unwanted item lies from the character (metres), or null with none around.</summary>
    internal static double? NearestJunkMetres(WorldSnapshot? world, BotProfile profile, Vec3? dump)
    {
        if (world?.Drops is not { Count: > 0 } drops || !profile.PickUpDrops)
            return null;
        double? nearest = null;
        foreach (var item in drops)
            if (IsJunk(item, world, profile, dump))
            {
                double away = item.Position.DistanceXY(world.Player) / 100.0;
                if (nearest is not double n || away < n)
                    nearest = away;
            }
        return nearest;
    }

    internal static bool MayCarryWantedBonus(int vnum, BotProfile profile)
    {
        if (profile.LootBonuses.Count == 0 || profile.LootBonusMaxLevel > 0 && ItemBook.Get(vnum)?.Level > profile.LootBonusMaxLevel)
            return false;
        var book = BonusKnowledge;
        // A line with item names is only about those items ("EXP on Deri Çizme": only Deri Çizme is picked up).
        return profile.LootBonuses.Any(w => w.Applies(vnum) && (book == null || book.CanCarry(vnum, ItemBonuses.NameOf(w.Type), w.Min)));
    }

    /// <summary>Around the spot where items were thrown away (world units, 10 m).</summary>
    internal const double DumpRange = 1000;

    /// <summary>A bonus of the item is on the bonus list, at least as big as wanted there.</summary>
    internal static bool GoodBonus(InventoryItem item, BotProfile profile) =>
        item.Bonuses is { Length: > 0 } bonuses && profile.LootBonuses.Count > 0 &&
        bonuses.Any(b => profile.LootBonuses.Any(w => ItemBonuses.Same(w.Type, b.Type) && b.Value >= w.Min && w.Applies(item.Vnum)));

    /// <summary>
    /// A costume or a pet: given by the game (a gift at the login, an event), not dropped by the mobs here. It coming into the
    /// bag was taken for a wrong pickup, to be thrown (2026-12-24, a costume given right at the login).
    /// </summary>
    internal static bool GivenItem(int vnum) => ItemBook.Get(vnum)?.Type is "ITEM_COSTUME" or "ITEM_PET";

    /// <summary>
    /// Whether an item that just came into the bag is one the loot choices want (else the bot took
    /// it by accident and it can go): a weapon or armour by its price or bonuses, the rest as on the ground.
    /// </summary>
    internal static bool KeepPicked(InventoryItem item, BotProfile profile)
    {
        if (AlwaysLoot(item.Vnum, profile) || Array.IndexOf(Loot.AllEventItems, item.Vnum) >= 0)
            return true;
        if (GivenItem(item.Vnum) && !profile.LootThrow.Contains(item.Vnum))
            return true;
        if (Loot.KindOf(item.Vnum) != LootKind.Equipment)
            return WantedLoot(new GroundItem(0, default, item.Vnum), profile);
        return !profile.LootThrow.Contains(item.Vnum) && !profile.LootSkip.Contains(item.Vnum) &&
               (profile.LootEquipment || GoodBonus(item, profile) ||
                profile.LootEquipmentMinGold > 0 && ItemBook.Get(item.Vnum)?.Sell >= profile.LootEquipmentMinGold);
    }

    /// <summary>An item ticked in the item list, or on the "always pick up" names (part of a name is enough).</summary>
    internal static bool AlwaysLoot(int vnum, BotProfile profile)
    {
        if (vnum > 1 && (profile.LootPick.Contains(vnum) || profile.EventLoot && Array.IndexOf(Loot.EventItems, vnum) >= 0))
            return true;
        // Rewards and specials: always — unless the user ticked them "At" or "Alma" (their choice wins).
        if (vnum > 1 && profile.LootRewards && Loot.IsReward(vnum) && !profile.LootThrow.Contains(vnum) && !profile.LootSkip.Contains(vnum))
            return true;
        if (profile.LootAlways.Length == 0 || vnum <= 1 || ItemBook.Get(vnum) is not { } info)
            return false;
        return profile.LootAlways.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(n => info.Name.Contains(n, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>Whether the bot should go for this mob, by the profile's choices. A mob that is
    /// attacking us is always fought back, and a Metin stone set to "first" is always gone for
    /// (the level and name filters are for mobs), low-level ones too (the user wants every stone cut).</summary>
    /// <param name="level">The character's level (0: unknown, no level check for stones).</param>
    /// <param name="fit">Leave out mobs too strong for the character (when "Güçlü moblara gitme"
    /// is on and no top level is set by hand).</param>
    internal static bool Wanted(WorldMob mob, BotProfile profile, int level = 0, bool fit = false)
    {
        if (fit && profile.AutoArea && profile.MaxMobLevel <= 0 && !mob.AttacksMe && MobFit.TooHard(mob, profile, level))
            return false;
        if (mob.IsMetin)
            return profile.Metins != MetinMode.Skip && (profile.Metins == MetinMode.Prefer || WantedByFilters(mob, profile));
        if (mob.AttacksMe)
            return true;
        return WantedByFilters(mob, profile);
    }

    private static bool WantedByFilters(WorldMob mob, BotProfile profile)
    {
        if (mob.AttacksMe)
            return true;
        if (profile.MaxMobLevel > 0 && mob.Level > profile.MaxMobLevel)
            return false;
        if (Names(profile.SkipMobs).Any(n => mob.Name.Contains(n, StringComparison.CurrentCultureIgnoreCase)))
            return false;
        var only = Names(profile.OnlyMobs);
        if (only.Count > 0 && !only.Any(n => mob.Name.Contains(n, StringComparison.CurrentCultureIgnoreCase)))
            return false;
        return true;
    }

    private static List<string> Names(string list) =>
        list.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    /// <summary>Where the selected mob is on screen, from memory (null when unknown or off screen).</summary>
    private static Point? MemoryTargetSpot(WorldSnapshot? world, int width, int height) =>
        world is { Target: { Hp: > 0 } target, Camera: { } camera } &&
        camera.ToScreen(target.Position, width, height) is PointF p && OnPlayfield(p, width, height)
            ? Point.Round(p)
            : null;

    /// <summary>On screen and not under the game's buttons (a click there would hit the button).</summary>
    internal static bool OnPlayfield(PointF p, int width, int height)
    {
        double x = p.X / width, y = p.Y / height;
        if (x < 0.02 || x > 0.98 || y < 0.04 || y > 0.9)
            return false;
        if (x > 0.86 && y < 0.36) // minimap, server name, clock
            return false;
        if (x < 0.11 && y > 0.18 && y < 0.78) // quest, message, event buttons on the left
            return false;
        return true;
    }

    /// <summary>"Mobları göster": the mobs around, read from memory, as text for the log.</summary>
    public string DescribeMobs()
    {
        if (World is not { } world)
            return "Mob listesi okunamadı: " + _memoryStatus + ". PARDUS'u yönetici olarak açtığından emin ol.";
        var mobs = world.ByDistance.ToList();
        var text = new StringBuilder();
        text.Append($"Bellekten: {mobs.Count} mob, {world.OtherPlayers} başka oyuncu (harita {world.MapName}, " +
                    $"konum X={world.Player.X:0}, Y={world.Player.Y:0}).");
        if (world.Target is { } target)
            text.Append($" Seçili hedef: {target.Name} (Sv {target.Level}) HP {target.Hp}/{target.MaxHp}.");
        if (world.Stats is { } stats)
            text.Append($" Karakter: Sv {world.Level}, HP {stats.Hp}/{stats.MaxHp}, MP {stats.Mp}/{stats.MaxMp}{(world.Dead ? ", ÖLÜ" : "")}.");
        if (world.Camera == null)
            text.Append(" Kamera okunamadı: moblar ekrana yerleştirilemiyor.");
        foreach (var mob in mobs.Take(12))
            text.Append($"\n  • {mob.Name} (Sv {mob.Level})  HP {mob.Hp}/{mob.MaxHp}  {mob.Position.DistanceXY(world.Player) / 100:0.0} m");
        if (mobs.Count > 12)
            text.Append($"\n  … ve {mobs.Count - 12} mob daha");
        return text.ToString();
    }
}
