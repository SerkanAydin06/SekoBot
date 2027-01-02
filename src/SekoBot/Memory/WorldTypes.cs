using System.Text;

namespace SekoBot.Memory;

/// <summary>A point in the game world (Unreal units: 100 = 1 metre; Z is up).</summary>
internal readonly record struct Vec3(double X, double Y, double Z)
{
    public double DistanceXY(Vec3 other) => Math.Sqrt(Math.Pow(X - other.X, 2) + Math.Pow(Y - other.Y, 2));

    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
}

/// <summary>The character's health and mana.</summary>
internal readonly record struct CharacterStats(int Hp, int Mp, int MaxHp, int MaxMp)
{
    public double HpFraction => (double)Hp / MaxHp;
    public double MpFraction => (double)Mp / MaxMp;
}

/// <summary>A mob that can be attacked.</summary>
/// <param name="AttacksMe">The mob is after our character.</param>
/// <param name="IsMetin">A Metin stone (doesn't move or fight back, has a lot of HP).</param>
/// <param name="Exp">Experience it gives when killed (the game's mob table).</param>
/// <param name="DamageMax">Its strongest hit.</param>
/// <param name="Radius">Its body size (capsule radius, world units).</param>
/// <param name="AttackRange">How far it hits from (the game's mob table, world units): 1 for a mob
/// that fights up close, 300 for an archer ("Siyah Rüzgar Okçusu", seen in the game).</param>
internal sealed record WorldMob(int Id, int Vnum, string Name, int Level, int Hp, int MaxHp, Vec3 Position,
    bool AttacksMe = false, bool IsMetin = false, int Exp = 0, int DamageMax = 0, double Radius = 40, int AttackRange = 0)
{
    /// <summary>The other player it is after ("" none, or us).</summary>
    public string AfterPlayer { get; init; } = "";
    /// <summary>What it is after, as the game keeps it (0: nothing).</summary>
    internal long After { get; init; }

    /// <summary>A boss by the game's mob table.</summary>
    public bool Boss { get; init; }
    /// <summary>One hit of it can take a big part of the character's whole HP (see <see cref="HeavyHit"/>).</summary>
    public bool HitsHard { get; init; }
    /// <summary>A strongest hit of this part of the character's full HP is a heavy one: four of them kill.</summary>
    public const double HeavyHit = 0.25;

    /// <summary>It shoots from afar (an archer): it doesn't come up to us.</summary>
    public bool Ranged => AttackRange >= RangedFrom;

    /// <summary>A mob hitting from this far (world units, 2 m) or further shoots from afar.</summary>
    public const int RangedFrom = 200;
}

/// <summary>What a skill does.</summary>
internal enum SkillKind
{
    /// <summary>Hits the enemy in front.</summary>
    Single,
    /// <summary>Hits several enemies around ("Alan etkisi").</summary>
    Area,
    /// <summary>Strengthens the character for a while (e.g. "Güçlü beden").</summary>
    Buff,
    /// <summary>Gives HP back (a shaman's healing): used when HP is low.</summary>
    Heal,
}

/// <summary>What else the game's description says about a skill.</summary>
[Flags]
internal enum SkillTraits
{
    None = 0,
    /// <summary>Hits the enemies in front ("Ön yüzey etkisi"), so several at once when they stand together.</summary>
    Front = 1,
    /// <summary>May stun the enemies ("Bayılma"): they stop hitting for a moment.</summary>
    Stun = 2,
    /// <summary>Pushes the enemies back ("Geri tepme").</summary>
    Knockback = 4,
    /// <summary>Reaches from afar ("uzaktan saldırı").</summary>
    Ranged = 8,
    /// <summary>A buff that makes the character walk slower ("Hareket hızını düşürür").</summary>
    SlowsMe = 16,
}

/// <summary>One of the character's skills, as the game describes it.</summary>
/// <param name="CooldownSec">Seconds before it can be used again ("sure").</param>
/// <param name="DurationSec">How long a buff lasts (0 for attacks).</param>
/// <param name="Distance">How far it reaches (world units; 0 for buffs on oneself).</param>
internal sealed record SkillInfo(int Id, string Name, int Level, SkillKind Kind, int Mana, int CooldownSec, int DurationSec, int Distance,
    SkillTraits Traits = SkillTraits.None)
{
    /// <summary>
    /// What a skill does, from the game's own texts: its type ("HP", "DEF_GRADE", …), the
    /// description, the properties and the formula. A formula taking away (−…) hurts the enemy:
    /// an attack (around us with "Alan etkisi", else one or the ones in front). Otherwise it helps
    /// us: HP back is a heal, anything else a buff. Every class's skills are told apart this way.
    /// </summary>
    public static (SkillKind Kind, SkillTraits Traits) Describe(string type, string description, string properties, string formula)
    {
        static bool Has(string text, string word) => text.Contains(word, StringComparison.OrdinalIgnoreCase);
        formula = formula.Trim();
        bool hurts = formula.Length > 0
            ? formula.StartsWith('-') || Has(description, "Negatif")
            : type == "HP" && !Has(description, "Pozitif");
        var traits = SkillTraits.None;
        if (hurts)
        {
            if (Has(properties, "Ön yüzey"))
                traits |= SkillTraits.Front;
            if (Has(properties, "Bayılma") || Has(properties, "Bayılt") || Has(properties, "Sersem"))
                traits |= SkillTraits.Stun;
            if (Has(properties, "Geri tepme") && !Has(properties, "Geri tepme yok"))
                traits |= SkillTraits.Knockback;
            if (Has(description, "uzaktan"))
                traits |= SkillTraits.Ranged;
            return (Has(properties, "Alan etkisi") ? SkillKind.Area : SkillKind.Single, traits);
        }
        if (Has(properties, "Hareket hızını düşürür") || Has(description, "Hareket hızını düşürür"))
            traits |= SkillTraits.SlowsMe;
        return (type == "HP" && formula.Length > 0 ? SkillKind.Heal : SkillKind.Buff, traits);
    }
}

/// <summary>Whose a ground item is. <see cref="NoOwner"/>: the owner's field is empty (never written), not "null" as the game
/// writes when an item becomes free — items that fell out of our sight may come so although they are someone's.</summary>
internal enum DropOwnership { NotRead, Ours, OursFree, Free, NoOwner, Others }

/// <summary>An item lying on the ground: its item number (1 = yang) and how many (the yang amount).</summary>
/// <param name="Takeable">The game lets us pick it up: ours, or free for everyone (null: not known).</param>
/// <param name="Owner">Whose it is while it isn't free ("" when free or not known).</param>
/// <param name="Mine">The game marks it as ours (from our kill; the mark stays after it is free for everyone).</param>
/// <param name="Locked">Still someone's (ours too): the game writes the owner's name over it.</param>
internal readonly record struct GroundItem(long Id, Vec3 Position, int Vnum = 0, int Count = 0, bool? Takeable = null, string Owner = "", bool Mine = false, bool Locked = false)
{
    /// <summary>Its place in the game's list of drops.</summary>
    public int Order { get; init; }
    /// <summary>Whose it is as the game's memory has it, for the log.</summary>
    public DropOwnership Whose { get; init; }
    /// <summary>One the bot threw away itself (2026-12-20: armour picked for its bonuses, thrown, and picked again a minute later).</summary>
    public bool Thrown { get; init; }
    public LootKind Kind => Loot.KindOf(Vnum);
}

/// <summary>An item in the bag with where its slot is drawn in the game window (client pixels);
/// <paramref name="Rect"/> is empty for slots on a page that isn't showing.</summary>
internal readonly record struct BagSlotView(int Slot, int Vnum, int Count, int Page, Rectangle Rect);

/// <summary>
/// The inventory window as drawn: whether it is open, where, which page (0-3) shows, where the page
/// buttons are (left to right), the items, and the "Evet" button of the "throw this item away?"
/// question when that is showing.
/// </summary>
/// <param name="MenuKnown">The item menu (one click on an item: "Kullan", "Yere at"…) is found in memory.</param>
/// <param name="DropButton">That menu's "Yere at", while the menu is showing.</param>
/// <param name="MenuSlot">The bag slot the menu is showing for.</param>
/// <param name="SellButton">That menu's "Sat" (only shown next to a market NPC, its shop open).</param>
/// <param name="OtherConfirm">The "evet" of another question showing (the sell question after "Sat").</param>
/// <param name="NpcShop">The market NPC whose shop window is open (9001…), 0 when none.</param>
internal sealed record BagLayout(bool Open, Rectangle Window, int Page, IReadOnlyList<Point> PageButtons,
    IReadOnlyList<BagSlotView> Items, Point? Confirm, bool MenuKnown = false, Point? DropButton = null, int MenuSlot = -1,
    Point? SellButton = null, int NpcShop = 0, Point? OtherConfirm = null, Rectangle DropBounds = default, Rectangle ConfirmBounds = default,
    Rectangle SellBounds = default, Rectangle OtherConfirmBounds = default, IReadOnlyList<Rectangle>? PageButtonBounds = null);

/// <summary>What kind of thing an item is, by its number (Metin2's item numbers).</summary>
internal enum LootKind { Unknown, Yang, Potion, Equipment, Other }

internal static class Loot
{
    /// <summary>The character's class ("warrior", "ninja", "sura", "shaman"; empty: not known — everything fits).</summary>
    public static volatile string CharacterClass = "";

    /// <summary>The class from the animation object's class name (Warrior_C, Ninja_C, Sura_C, Shaman_C; a "2" for the other gender).</summary>
    public static string ClassOf(string animClass)
    {
        string n = animClass.ToLowerInvariant();
        return n.StartsWith("warrior") ? "warrior" : n.StartsWith("ninja") || n.StartsWith("assassin") ? "ninja"
             : n.StartsWith("sura") ? "sura" : n.StartsWith("shaman") ? "shaman" : n.Replace("_c", "");
    }

    /// <summary>
    /// Whether the character's class can wear this weapon or armour (anything else, or the class unknown: yes).
    /// Weapons by kind: warrior swords and two-handed, ninja daggers, bows and swords, sura swords, shaman bells and
    /// fans. Body armour and helmets: a warrior wears plate ("Plaka", "Zırh") and helmets ("Miğfer", "Kask").
    /// Necklaces, earrings, bracelets, shoes and shields fit everybody.
    /// </summary>
    public static bool FitsClass(int vnum, string? characterClass = null)
    {
        string cls = characterClass ?? CharacterClass;
        if (cls.Length == 0 || ItemBook.Get(vnum) is not { } info)
            return true;
        // The game says who can't wear it (a sura's suit is called "… Plaka Zırh" too).
        string anti = cls switch { "warrior" => "ANTI_MUSA", "ninja" => "ANTI_ASSASSIN", "sura" => "ANTI_SURA", "shaman" => "ANTI_MUDANG", _ => "" };
        if (anti.Length > 0 && info.Anti.Contains(anti, StringComparison.Ordinal))
            return false;
        if (info.Type == "ITEM_WEAPON")
            return info.SubType switch
            {
                "WEAPON_ARROW" or "WEAPON_QUIVER" => cls == "ninja",
                "WEAPON_SWORD" => cls is "warrior" or "ninja" or "sura",
                "WEAPON_TWO_HANDED" => cls == "warrior",
                "WEAPON_DAGGER" or "WEAPON_BOW" => cls == "ninja",
                "WEAPON_BELL" or "WEAPON_FAN" => cls == "shaman",
                "WEAPON_CLAW" => false,
                _ => true,
            };
        if (info.Type == "ITEM_ARMOR" && info.Anti.Length > 0)
            return true;
        if (info.Type == "ITEM_ARMOR" && info.SubType is "ARMOR_BODY" or "ARMOR_HEAD" && cls == "warrior")
            return info.Name.Contains("Plaka", StringComparison.OrdinalIgnoreCase) || info.Name.Contains("Zırh", StringComparison.OrdinalIgnoreCase)
                || info.Name.Contains("Miğfer", StringComparison.OrdinalIgnoreCase) || info.Name.Contains("Kask", StringComparison.OrdinalIgnoreCase);
        return true;
    }

    /// <summary>
    /// Rewards and special things, always picked up (the user: "event and every kind of reward, always"): boxes,
    /// keys, gift boxes, skill books, quest items, polymorph marbles, and the usable specials (scrolls, stones,
    /// bonus changers, buffs). Potions and materials go by their own choices.
    /// </summary>
    public static bool IsReward(int vnum) => ItemBook.Get(vnum) is { } info && (info.Type is "ITEM_GIFTBOX" or "ITEM_TREASURE_BOX"
        or "ITEM_TREASURE_KEY" or "ITEM_SKILLBOOK" or "ITEM_QUEST" or "ITEM_POLYMORPH" or "ITEM_UNIQUE" or "ITEM_SPECIAL"
        || info.Type == "ITEM_USE" && info.SubType is "USE_SPECIAL" or "USE_AFFECT" or "USE_TUNING" or "USE_CHANGE_ATTRIBUTE"
            or "USE_CREATE_STONE" or "USE_DETACHMENT" or "USE_POTION_NODELAY" or "SPECIAL_MAP" or "USE_ABILITY_UP" or "USE_ADD_ATTRIBUTE");
    /// <summary>The items of the drop events going on now (set by the engine): picked up like "Topla".</summary>
    public static volatile int[] EventItems = [];
    /// <summary>Every event reward ever seen, whatever the settings: never thrown away.</summary>
    public static volatile int[] AllEventItems = [];

    /// <summary>
    /// Whether the number can be an event's item: a real one, and no weapon or armour (the game's event list read while it
    /// was being filled gave the numbers of 26 swords and seven like 1288875312, which were then "event items" for good:
    /// picked up always, never sold; 2026-12-21 and 2026-12-25 07:29).
    /// </summary>
    public static bool CanBeEvent(int vnum) => IsVnum(vnum) && KindOf(vnum) is not (LootKind.Unknown or LootKind.Yang or LootKind.Equipment);
    /// <summary>The game's numbers end at about 100,000.</summary>
    public static bool IsVnum(int vnum) => vnum is > 0 and < 1_000_000;

    public static LootKind KindOf(int vnum) => vnum > 1 && ItemBook.Get(vnum) is { } info ? info switch
    {
        { SubType: "USE_POTION" } => LootKind.Potion,
        { Type: "ITEM_WEAPON" or "ITEM_ARMOR" } => LootKind.Equipment,
        _ => LootKind.Other,
    } : vnum switch
    {
        <= 0 => LootKind.Unknown,
        1 => LootKind.Yang,
        >= 27000 and < 28000 => LootKind.Potion,
        < 8000 => LootKind.Equipment,                      // weapons
        >= 11000 and < 18000 => LootKind.Equipment,        // armour, helmets, shields, jewellery, shoes
        _ => LootKind.Other,                               // materials, books, scrolls, …
    };
}

/// <summary>A kind of mob on the current map, as the game describes it: level, experience, the
/// yang it drops (min–max), the one item the game lists for it (often a material, e.g. Kaplan →
/// Kaplan Postu) and how many of it are placed on the map.</summary>
internal sealed record MobInfo(int Vnum, string Name, int Level, int Exp, int GoldMin, int GoldMax, int DropItem, int Spawns)
{
    /// <summary>What else the table says of it (kept to learn from; the texts as the game writes them).</summary>
    public MobTraits? Traits { get; init; }
}

/// <summary>A kind of mob in a fight, from the game's mob table (its field names: rank, RACE_FLAG, AI_FLAG, def, damge_min/max,
/// maxHP, AGGRESSIVE_SIGHT, ENCHANT_POISON, ENCHANT_STUN).</summary>
internal sealed record MobTraits(string Rank, string Race, string Ai, int Defence, int DamageMin, int DamageMax, int MaxHp, int Sight, int Poison, int Stun);

/// <summary>A mob that just died (it stays in the world for a moment).</summary>
internal readonly record struct DeadMob(int Id, Vec3 Position);

/// <summary>A townsfolk NPC seen (not a mob: a market, the bank, …): its number and where it stands.</summary>
internal readonly record struct TownNpc(int Vnum, Vec3 Position);

/// <summary>Another player around.</summary>
/// <param name="IsGm">The game marks the player as a game master.</param>
/// <param name="Empire">The player's kingdom ("ırk": 1, 2, 3; 0 not known).</param>
/// <param name="PvpMode">The player's fight mode (0: peaceful; anything else: may attack players).</param>
/// <param name="TargetsMe">The player has us as its target.</param>
/// <param name="Guild">The player's guild ("lonca"; "" none).</param>
/// <param name="Class">"warrior", "ninja", "sura", "shaman" (from its animation, as our own); "" not known.</param>
/// <param name="Attacking">It is hitting (whom isn't told).</param>
/// <param name="SkillOnMe">Its skill is meant for us.</param>
internal sealed record OtherPlayer(string Name, bool IsGm, Vec3 Position, int Level = 0, int Empire = 0, int PvpMode = 0, bool TargetsMe = false,
    string Guild = "", string Class = "", bool Attacking = false, bool SkillOnMe = false)
{
    /// <summary>A game master: marked as one, or "[GM]"-style tag in the name.</summary>
    public bool LooksLikeGm => IsGm || IsGmName(Name);

    /// <summary>A "[GM]"-style tag in a name.</summary>
    public static bool IsGmName(string name) => name.Contains("[GM]", StringComparison.OrdinalIgnoreCase) ||
                                                 name.Contains("[GA]", StringComparison.OrdinalIgnoreCase) ||
                                                 name.Contains("[SA]", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A stack in the inventory: the item number (vnum) and how many; a weapon's or armour's bonuses ("efsun").</summary>
internal readonly record struct InventoryItem(int Slot, int Vnum, int Count, ItemBonus[]? Bonuses = null);

/// <summary>The character's progress: experience, money and inventory.</summary>
/// <param name="QuickSlots">What the quick slot keys 1, 2, … point at: an inventory slot
/// (0 or more), or a skill (negative).</param>
/// <param name="InventoryEnd">The last inventory slot that can be used (the locked pages come after it).</param>
internal sealed record CharacterProgress(long Exp, long NeedExp, long Yang,
    IReadOnlyList<InventoryItem> Inventory, IReadOnlyList<int> QuickSlots, int InventoryEnd = 0)
{
    /// <summary>Slots 1–10 are the equipment the character wears; the bag starts at 11.
    /// Each page is 6 columns × 8 rows.</summary>
    public const int FirstBagSlot = 11, Columns = 6;

    /// <summary>
    /// Empty bag slots. Swords, bows, two-handed weapons and armour fill two slots, one under
    /// the other; everything else one. Items this isn't sure about count as one slot,
    /// so "0 free" really means full. Null when the bag size isn't known.
    /// </summary>
    public int? FreeSlots()
    {
        if (InventoryEnd < FirstBagSlot)
            return null;
        var used = new HashSet<int>();
        foreach (var item in Inventory)
        {
            if (item.Slot < FirstBagSlot || item.Slot > InventoryEnd)
                continue;
            used.Add(item.Slot);
            if (TwoSlots(item.Vnum) && item.Slot + Columns <= InventoryEnd)
                used.Add(item.Slot + Columns);
        }
        return InventoryEnd - FirstBagSlot + 1 - used.Count;
    }

    /// <summary>
    /// Whether a tall item (armour, sword, bow…) still fits: two empty slots one under the other on
    /// the same page. Null when the bag size isn't known.
    /// </summary>
    public bool? TallSpace()
    {
        if (InventoryEnd < FirstBagSlot)
            return null;
        var used = new HashSet<int>();
        foreach (var item in Inventory)
        {
            if (item.Slot < FirstBagSlot || item.Slot > InventoryEnd)
                continue;
            used.Add(item.Slot);
            if (TwoSlots(item.Vnum))
                used.Add(item.Slot + Columns);
        }
        for (int slot = FirstBagSlot; slot + Columns <= InventoryEnd; slot++)
            if ((slot - FirstBagSlot) % (Columns * 8) / Columns < 7 && !used.Contains(slot) && !used.Contains(slot + Columns))
                return true;
        return false;
    }

    /// <summary>Tall items, as seen in the game's inventory: swords (0–999), bows (2000–2999),
    /// two-handed (3000–3999) and armour (11000–11999). Daggers, fans, bells and the rest are
    /// counted as one slot.</summary>
    internal static bool TwoSlots(int vnum) =>
        vnum is >= 0 and < 1000 or >= 2000 and < 4000 or >= 11000 and < 12000;

    /// <summary>A stack that size is full (the game's usual limit).</summary>
    public const int FullStack = 200;

    /// <summary>
    /// Whether an item lying on the ground can still go into the bag: yang always; an item that adds
    /// to a stack already in the bag (a stack not full yet); otherwise a free slot is needed — for a
    /// tall item (armour, sword…) two, one under the other. True when the bag isn't known.
    /// </summary>
    public bool Fits(int vnum)
    {
        if (vnum == 1 || FreeSlots() is not int free)
            return true;
        if (Inventory.Any(i => i.Slot >= FirstBagSlot && i.Vnum == vnum && i.Count is > 1 and < FullStack))
            return true;
        if (free <= 0)
            return false;
        return !TwoSlots(vnum) || TallSpace() != false;
    }

    /// <summary>How many of an item are in the whole inventory.</summary>
    public int Count(int vnum) => Inventory.Where(i => i.Vnum == vnum).Sum(i => i.Count);

    /// <summary>
    /// A potion key: the item on its quick slot and how many of it are in the bag (all stacks).
    /// When the stack on the key is used up the game moves the key on to the next stack of the same
    /// potion by itself (seen: key 1 went from slot 42 to 43); for a moment the slot can read empty,
    /// so the item seen there before (<paramref name="known"/>) is still counted, with OnKey false.
    /// </summary>
    public PotionKey Potion(int number, int? known)
    {
        int? vnum = QuickSlotVnum(number);
        if (vnum is int onKey)
            return new PotionKey(onKey, Count(onKey), true);
        return known is int k ? new PotionKey(k, Count(k), false) : new PotionKey(null, 0, false);
    }

    /// <summary>The item on quick slot key <paramref name="number"/> (1 = key "1"), or null.</summary>
    public int? QuickSlotVnum(int number)
    {
        if (number < 1 || number > QuickSlots.Count || QuickSlots[number - 1] is not (>= 0 and var slot))
            return null;
        return Inventory.FirstOrDefault(i => i.Slot == slot) is { Count: > 0 } item ? item.Vnum : null;
    }
}

/// <summary>The potion on a key: its item, how many are in the bag, and whether the key still holds it.</summary>
internal sealed record PotionKey(int? Vnum, int InBag, bool OnKey)
{
    /// <summary>What pressing the key can drink: every stack (the game moves on to the next one).</summary>
    public int Drinkable => InBag;
}

/// <summary>Where the game camera is and where it looks (Unreal's FMinimalViewInfo).</summary>
internal sealed record CameraView(Vec3 Location, double Pitch, double Yaw, double Roll, double Fov)
{
    /// <summary>Where a world point shows up in a <paramref name="width"/>×<paramref name="height"/>
    /// picture of the game, or null when it is behind the camera.</summary>
    public PointF? ToScreen(Vec3 point, int width, int height)
    {
        double p = Pitch * Math.PI / 180, y = Yaw * Math.PI / 180, r = Roll * Math.PI / 180;
        double sp = Math.Sin(p), cp = Math.Cos(p), sy = Math.Sin(y), cy = Math.Cos(y), sr = Math.Sin(r), cr = Math.Cos(r);
        // Camera axes: forward, right, up.
        double fx = cp * cy, fy = cp * sy, fz = sp;
        double rx = sr * sp * cy - cr * sy, ry = sr * sp * sy + cr * cy, rz = -sr * cp;
        double ux = -(cr * sp * cy + sr * sy), uy = cy * sr - cr * sp * sy, uz = cr * cp;
        double dx = point.X - Location.X, dy = point.Y - Location.Y, dz = point.Z - Location.Z;
        double depth = dx * fx + dy * fy + dz * fz;
        if (depth < 1)
            return null;
        double right = dx * rx + dy * ry + dz * rz, up = dx * ux + dy * uy + dz * uz;
        double focal = width / 2.0 / Math.Tan(Math.Clamp(Fov, 1, 170) * Math.PI / 360);
        return new PointF((float)(width / 2.0 + right * focal / depth), (float)(height / 2.0 - up * focal / depth));
    }

    /// <summary>Turns a world direction on the ground into screen directions: (right, up) on screen.
    /// W walks "screen up", D "screen right".</summary>
    public (double Right, double Up) ToScreenDirection(double dx, double dy)
    {
        double yaw = Yaw * Math.PI / 180;
        double forwardX = Math.Cos(yaw), forwardY = Math.Sin(yaw);
        return (dx * -forwardY + dy * forwardX, dx * forwardX + dy * forwardY);
    }
}

/// <summary>One look at the game world.</summary>
/// <param name="OtherPlayers">Other players around (not mobs).</param>
/// <param name="Target">The mob selected in the game (its bar shows at the top), or null.</param>
/// <param name="Stats">The character's HP/MP, when they look valid.</param>
/// <param name="Dead">The character is dead.</param>
/// <param name="DeadMobs">Mobs that just died.</param>
/// <param name="Progress">Experience, money and inventory, when they could be read.</param>
/// <param name="Players">The other players around (with <paramref name="OtherPlayers"/> of them).</param>
/// <param name="Drops">Items lying on the ground.</param>
/// <param name="InSafeZone">The character is in a safe zone (town).</param>
/// <param name="OpenWindows">The game's windows (UI parts like "EscMenu", "inventory") that are showing.</param>
/// <param name="ReviveIn">The death window is showing: seconds until "Burada yeniden başla" can be
/// clicked (0 or less = now). Null when the window isn't showing.</param>
internal sealed record WorldSnapshot(Vec3 Player, CameraView? Camera, IReadOnlyList<WorldMob> Mobs, int OtherPlayers, string MapName,
    WorldMob? Target = null, CharacterStats? Stats = null, bool Dead = false, int Level = 0,
    IReadOnlyList<DeadMob>? DeadMobs = null, CharacterProgress? Progress = null, IReadOnlyList<OtherPlayer>? Players = null,
    IReadOnlyList<GroundItem>? Drops = null, bool InSafeZone = false, IReadOnlyList<string>? OpenWindows = null,
    double? ReviveIn = null, IReadOnlyList<SkillInfo>? Skills = null, double AttackDistance = 0, int AttackPower = 0,
    bool Stunned = false, IReadOnlyList<double?>? SkillWaits = null, IReadOnlyList<TownNpc>? TownNpcs = null, string Server = "", int Channel = 0,
    IReadOnlyList<GameEffect>? Effects = null)
{
    /// <summary>Which way the character faces in the world (degrees, 0 = +X), when known.</summary>
    public double? Facing { get; init; }

    /// <summary>The game's "botter" window, while it shows (0: it doesn't).</summary>
    public long BotCheck { get; init; }

    /// <summary>The bot is short of yang for potions: things worth selling are picked up too (set by the engine).</summary>
    public bool SellLoot { get; init; }

    /// <summary>Dead, and "Burada yeniden başla" can be clicked.</summary>
    public bool ReviveReady => Dead && ReviveIn is <= 0;

    /// <summary>The selected mob's health (0..1); 0 when nothing (alive) is selected.</summary>
    public double TargetHp => Target is { MaxHp: > 0 } t ? Math.Clamp((double)t.Hp / t.MaxHp, 0, 1) : 0;

    /// <summary>Mobs nearest first.</summary>
    public IEnumerable<WorldMob> ByDistance => Mobs.OrderBy(m => m.Position.DistanceXY(Player));
}

/// <summary>
/// An effect on the character, as the top left of the screen shows it (UI_C.ustData.usts; seen 2026-12-19: the Punç
/// gives "EXP +%10" 66, "Hareket hızı arttırıldı" 8 and "Saldırı Değeri +" 10, 30 minutes; a skill buff "Güçlü beden" 19 has no end).
/// </summary>
/// <param name="Left">Until it ends; null when it has no end shown (a skill's buff).</param>
internal sealed record GameEffect(int Id, string Text, TimeSpan? Left);
