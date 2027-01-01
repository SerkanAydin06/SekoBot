using SekoBot.Memory;

namespace SekoBot.Vision;

/// <summary>A skill on a quick slot key, with what the game says about it.</summary>
/// <param name="Range">How far it reaches (world units; 0 = unknown or on oneself).</param>
internal sealed record SkillSlot(Keys Key, string Name, SkillKind Kind, int Mana, int CooldownSec, int DurationSec,
    int Range = 0, SkillTraits Traits = SkillTraits.None, int Level = 0, double? Wait = null)
{
    /// <summary>In words, for the log and the window: what it is, how long, how often, what it costs.</summary>
    public string Describe()
    {
        var parts = new List<string>
        {
            Kind switch
            {
                SkillKind.Buff => "güçlendirme",
                SkillKind.Heal => "can doldurma",
                SkillKind.Area => Traits.HasFlag(SkillTraits.Ranged) ? "uzaktan alan saldırısı" : "çevreye alan saldırısı",
                _ => Traits.HasFlag(SkillTraits.Front) ? "öndekilere saldırı" : "tek hedef saldırı",
            },
        };
        if (Range > 0 && Kind is SkillKind.Area or SkillKind.Single)
            parts.Add($"{Range / 100.0:0.#} m");
        if (Traits.HasFlag(SkillTraits.Stun))
            parts.Add("bayıltır");
        if (Traits.HasFlag(SkillTraits.Knockback))
            parts.Add("geri iter");
        if (DurationSec > 0)
            parts.Add($"{DurationSec} sn sürer");
        if (CooldownSec > 0)
            parts.Add($"{CooldownSec} sn'de bir");
        if (Mana > 0)
            parts.Add($"{Mana} MP");
        if (Traits.HasFlag(SkillTraits.SlowsMe))
            parts.Add("yavaşlatır, dövüşte tazelenir");
        return string.Join(", ", parts);
    }
}

/// <summary>A mob the bot may go for: where it is on screen, how far (world units), from how far
/// it can be hit, and what killing it is worth.</summary>
/// <param name="Reach">Centre-to-centre distance from which the character hits it.</param>
/// <param name="Priority">A mob to go for first (attacking us, or a preferred Metin stone).</param>
/// <param name="AttacksMe">The mob is after us.</param>
/// <param name="Group">The spawn group it belongs to (mobs of a group come together when one is hit); 0 = none.</param>
/// <param name="Position">Where it is in the world, when known.</param>
/// <param name="Ranged">It shoots from afar (an archer): it doesn't come up to us, it has to be walked to.</param>
internal sealed record TargetInfo(int Id, Point Spot, double Distance, double Reach, int Exp, int Hp, int MaxHp,
    int DamageMax, bool Priority, bool AttacksMe = false, int Group = 0, Vec3? Position = null, bool Ranged = false);

/// <summary>An item on the ground and where it is on screen.</summary>
/// <param name="Special">Ticked "Topla" / on the "always pick up" names: gone for even while mobs attack us.</param>
/// <param name="At">Where it lies in the world (from memory), for the way round the map's obstacles.</param>
/// <param name="Far">Further off than items are gone for: an important one to go back for.</param>
internal readonly record struct GroundSpot(long Id, Point Spot, bool Special = false, Vec3? At = null, bool Far = false, string Name = "", bool Valuable = false);

/// <summary>An item on the ground as the pickup key sees it: its place in the game's list, and whether it is unwanted.</summary>
/// <param name="Idle">Neither wanted nor in the way (a potion with potions left lying): not pressed for, no harm when it comes along.</param>
internal readonly record struct GroundPick(long Id, Vec3 At, int Order, bool Junk, bool Idle = false);

/// <summary>Somebody standing or walking near the character that can't be walked through (from memory): a mob (wanted
/// or not) or another player.</summary>
/// <param name="Id">The mob's number (as in <see cref="TargetInfo"/>); below 0 for a player.</param>
/// <param name="Asleep">A mob that isn't after us: kept further away from, not to wake it.</param>
internal readonly record struct WorldBody(int Id, Vec3 At, double Radius, bool Player, bool Asleep);

/// <summary>Everything the bot knows about one moment. The brain never sees pixels or memory.</summary>
/// <param name="Hp">The character's HP (0..1), from memory; null when it can't be read.</param>
/// <param name="TargetHp">The selected mob's HP (0..1; 0 = nothing selected), from memory; null when unknown.</param>
internal sealed record GameState(
    TimeSpan Time,
    int Width,
    int Height,
    double? Hp,
    double? Mp,
    double? TargetHp,
    double AnalysisMs)
{
    public bool HasTarget => TargetHp is > 0.01;

    /// <summary>The mobs on screen (client pixels, nearest to the character first), from memory.</summary>
    public IReadOnlyList<Point> MobCandidates { get; init; } = [];

    /// <summary>Mobs to go for before the others (attacking us, or Metin stones when preferred).</summary>
    public IReadOnlyList<Point> PriorityMobs { get; init; } = [];

    /// <summary>The mobs with their distance, reach and value (from memory); empty without memory.</summary>
    public IReadOnlyList<TargetInfo> Targets { get; init; } = [];

    /// <summary>Everybody around the character (mobs and players), to walk round them; empty without memory.</summary>
    public IReadOnlyList<WorldBody> Bodies { get; init; } = [];

    /// <summary>The saved farm spot to walk to before starting, when it is used.</summary>
    public Vec3? FarmSpot { get; init; }

    /// <summary>The middle of the place farmed at (world); null when unknown.</summary>
    public Vec3? Home { get; init; }

    /// <summary>Attack off: the character followed (it kills, we pick up) and where it is.</summary>
    public (string Name, Vec3 Position)? Follow { get; init; }

    /// <summary>Where the mobs were seen most (world), to walk to when none is on screen.</summary>
    public Vec3? Hotspot { get; init; }

    /// <summary>The character's attack value (to guess how long a mob takes to kill).</summary>
    public int AttackPower { get; init; }

    /// <summary>The effects on the character (top left of the screen), from memory; null when unknown.</summary>
    public IReadOnlyList<GameEffect>? Effects { get; init; }

    /// <summary>The item on quick slot 5 (its vnum), from memory; null when none or unknown.</summary>
    public int? Slot5Item { get; init; }

    /// <summary>Mobs attacking the character (on screen).</summary>
    public IReadOnlyList<Point> Attackers { get; init; } = [];

    /// <summary>The character's skills on quick slot keys (from memory).</summary>
    public IReadOnlyList<SkillSlot> Skills { get; init; } = [];

    /// <summary>Skills the character learned that sit on no quick slot (the bot can't press them).</summary>
    public IReadOnlyList<string> SkillsOffSlots { get; init; } = [];

    /// <summary>MP in points (for skill costs), when known.</summary>
    public int? MpPoints { get; init; }

    /// <summary>HP potions left in the inventory, when known.</summary>
    public int? HpPotionsLeft { get; init; }

    /// <summary>Few HP potions left and none to be had for now (the yang doesn't reach): farm sparingly.</summary>
    public bool SavePotions { get; init; }

    /// <summary>The bot buys its potions itself, at a shop it knows here: running out is no reason to stop.</summary>
    public bool BuysPotions { get; init; }

    /// <summary>Items on the ground close to the character (on screen).</summary>
    public IReadOnlyList<GroundSpot> Drops { get; init; } = [];

    /// <summary>Important items seen before, further off (see <see cref="Bot.PreciousDrops"/>), nearest first.</summary>
    public IReadOnlyList<GroundSpot> FarDrops { get; init; } = [];

    /// <summary>Empty slots in the bag (null: not known).</summary>
    public int? FreeSlots { get; init; }

    /// <summary>Items on the ground not wanted (on screen, may be off the playfield).</summary>
    public IReadOnlyList<Point> Junk { get; init; } = [];

    /// <summary>All items on the ground near the character, for what the pickup key takes (null: not known).</summary>
    public IReadOnlyList<GroundPick>? Picks { get; init; }

    /// <summary>The item on the ground right by the character to pick up with a second key press after a fight
    /// (picking up off); null with none.</summary>
    public long? NearbyPickupId { get; init; }

    /// <summary>How far the closest unwanted item lies from the character (metres, from memory); null with none.</summary>
    public double? JunkNearMetres { get; init; }

    /// <summary>The character is moving (its position changed a moment ago) — null when not known.</summary>
    public bool? Walking { get; init; }

    /// <summary>The character's position in the world, from memory.</summary>
    public Vec3? Position { get; init; }

    /// <summary>The game camera (which way "screen up" points in the world).</summary>
    public CameraView? Camera { get; init; }

    /// <summary>The map the character is on ("c3"), from memory; empty when not known.</summary>
    public string MapName { get; init; } = "";

    /// <summary>The character is dead.</summary>
    public bool Dead { get; init; }
    /// <summary>The character is stunned (can't move or hit for a moment).</summary>
    public bool Stunned { get; init; }

    /// <summary>"Burada yeniden başla" can be clicked (its text turned white).</summary>
    public bool ReviveReady { get; init; }
    /// <summary>Killed by a player who is still around: "Burada yeniden başla" waits (see BotEngine.PvpTick).</summary>
    public bool HoldRevive { get; init; }
    /// <summary>This death: "Şehirde yeniden başla" (killed by players twice in a short time; see BotEngine.Moves).</summary>
    public bool ReviveInTown { get; init; }

    public bool WindowsUnreadable { get; init; }
    public string? PopupTarget { get; init; }

    /// <summary>The game's message window is open: someone may be typing in it, so no key is pressed
    /// (they would end up in the text: "ggggg").</summary>
    public bool Typing { get; init; }

    /// <summary>Where the selected mob is on screen (client pixels), if known.</summary>
    public Point? TargetSpot { get; init; }
}
