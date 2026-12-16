using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Memory;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

public class LootTests
{
    [Fact]
    public void Items_seen_in_the_bag_are_known_on_the_ground()
    {
        // Before: a number in the material range is "other".
        Assert.Equal(LootKind.Other, Loot.KindOf(91001));
        // Learned from the bag (as read in the game: an earring, ITEM_ARMOR / ARMOR_EAR, 1700 yang).
        ItemBook.Learn(new ItemInfo(91001, "Gümüş Küpe+3", "ITEM_ARMOR", "ARMOR_EAR", 1700));
        Assert.Equal(LootKind.Equipment, Loot.KindOf(91001));
        Assert.Equal("Gümüş Küpe+3", ItemBook.NameOf(91001));
        Assert.Equal("eşya #91999", ItemBook.NameOf(91999));
        ItemBook.Learn(new ItemInfo(91002, "Kırmızı İksir(O)", "ITEM_USE", "USE_POTION", 96));
        Assert.Equal(LootKind.Potion, Loot.KindOf(91002));
    }

    [Fact]
    public void Equipment_worth_enough_is_picked_up_even_with_equipment_off()
    {
        ItemBook.Learn(new ItemInfo(92001, "Bakır Küpe+5", "ITEM_ARMOR", "ARMOR_EAR", 4000));
        ItemBook.Learn(new ItemInfo(92002, "Mızrak+4", "ITEM_WEAPON", "WEAPON_TWO_HANDED", 400));
        GroundItem Drop(int vnum) => new(1, new Vec3(0, 0, 0), vnum, 1);
        // The limit is what a shop pays: a fifth of the game's price (4000 → 800, 400 → 80).
        var p = new BotProfile { LootEquipment = false, LootEquipmentMinGold = 500 };
        Assert.True(BotEngine.WantedLoot(Drop(92001), p));
        Assert.False(BotEngine.WantedLoot(Drop(92002), p));
        p.LootEquipmentMinGold = 1000;                          // 800 in the shop: not enough
        Assert.False(BotEngine.WantedLoot(Drop(92001), p));
        p.LootEquipmentMinGold = 500;
        p.LootEquipmentMinGold = 0;
        Assert.False(BotEngine.WantedLoot(Drop(92001), p));
    }

    [Fact]
    public void Picks_up_what_lies_around_before_gathering_the_next_group()
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = true, PullGroups = true };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        var center = new Point(960, 540);
        // A fresh group 6 m to the right; yang lying 2 m to the left.
        TargetInfo[] group = [new(20, new Point(center.X + 120, center.Y), 600, 130, 103, 305, 305, 56, false, false, 20),
                              new(21, new Point(center.X + 130, center.Y + 10), 620, 130, 103, 305, 305, 56, false, false, 20)];
        var actions = new List<BotAction>();
        for (double t = 0; t < 1000; t += 100)
            actions.AddRange(brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), 1920, 1080, 1, 1, 0, 1)
            {
                Targets = group, Walking = true, AttackPower = 189,
                Drops = [new GroundSpot(7, new Point(center.X - 60, center.Y))],
            }));
        Assert.Contains(actions, a => a is KeyDownAction d && d.Key == p.Keys.MoveLeft);
        Assert.DoesNotContain(actions, a => a is NoteAction n && n.Text.Contains("toplanıyor"));
    }
}

public class TimedPickupTests
{
    private static int Taps(bool walkToDrops)
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = walkToDrops, PullGroups = false };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        int taps = 0;
        for (double t = 0; t < 10_000; t += 100)
            taps += brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), 1920, 1080, 1, 1, 0, 1) { Walking = true })
                .Count(a => a is KeyTapAction k && k.Key == p.Keys.Pickup);
        return taps;
    }

    [Fact]
    public void No_z_every_few_seconds_while_the_bot_walks_to_the_items_itself()
    {
        Assert.Equal(0, Taps(walkToDrops: true));     // Z only on an item it chose
        Assert.InRange(Taps(walkToDrops: false), 4, 10); // the old way: every ~1.5 s
    }
}

public class LootWhileFightingTests
{
    private static readonly Point Center = new(960, 540);

    private static (Brain, BotProfile) Ready()
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = true, PullGroups = false };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        return (brain, p);
    }

    private static List<BotAction> Run(Brain brain, double from, double to, TargetInfo[] mobs, GroundSpot[] drops)
    {
        var all = new List<BotAction>();
        for (double t = from; t < to; t += 100)
            all.AddRange(brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), 1920, 1080, 1, 1, 0, 1)
                { Targets = mobs, Drops = drops, Walking = true, AttackPower = 189 }));
        return all;
    }

    [Fact]
    public void Keeps_hitting_and_picks_up_what_lies_at_its_feet()
    {
        var (brain, p) = Ready();
        TargetInfo[] mob = [new(1, new Point(Center.X + 20, Center.Y), 80, 130, 103, 305, 305, 56, true, true)];
        var fight = Run(brain, 0, 3000, mob, [new GroundSpot(7, new Point(Center.X + 10, Center.Y + 10))]);
        Assert.Contains(fight, a => a is KeyDownAction d && d.Key == p.Keys.Attack);
        Assert.DoesNotContain(fight, a => a is KeyUpAction u && u.Key == p.Keys.Attack);
        Assert.True(fight.Count(a => a is KeyTapAction k && k.Key == p.Keys.Pickup) >= 2);
    }

    [Fact]
    public void Nothing_is_picked_up_as_a_mob_beside_us_dies()
    {
        // Its junk falls at our feet that very moment and would be taken instead (the user, 2026-12-17).
        var (brain, p) = Ready();
        TargetInfo Mob(int id, int hp) => new(id, new Point(Center.X + 20, Center.Y), 80, 130, 103, hp, 305, 56, true, true);
        GroundSpot[] drop = [new GroundSpot(7, new Point(Center.X + 10, Center.Y + 10))];
        bool Pressed(List<BotAction> did) => did.Any(a => a is KeyTapAction k && k.Key == p.Keys.Pickup);
        Assert.False(Pressed(Run(brain, 0, 1500, [Mob(1, 60), Mob(2, 305)], drop)));      // about to die
        Assert.False(Pressed(Run(brain, 1500, 2500, [Mob(2, 305)], drop)));               // just dead
        Assert.True(Pressed(Run(brain, 2500, 4500, [Mob(2, 305)], drop)));                // its items are on the screen by now
    }

    [Fact]
    public void Lets_go_of_attack_and_goes_for_the_items_when_no_mob_is_left()
    {
        var (brain, p) = Ready();
        TargetInfo[] mob = [new(1, new Point(Center.X + 20, Center.Y), 80, 130, 103, 305, 305, 56, true, true)];
        Run(brain, 0, 2000, mob, []);                                              // fighting, attack held
        var loot = Run(brain, 2000, 3000, [], [new GroundSpot(7, new Point(Center.X - 80, Center.Y))]);
        Assert.Contains(loot, a => a is KeyUpAction u && u.Key == p.Keys.Attack);
        Assert.Contains(loot, a => a is KeyDownAction d && d.Key == p.Keys.MoveLeft);
        // A mob far off (not attacking) and items here: items first, attack stays off.
        var (brain2, p2) = Ready();
        Run(brain2, 0, 2000, mob, []);
        TargetInfo[] far = [new(2, new Point(Center.X + 400, Center.Y), 1500, 130, 103, 305, 305, 56, false, false)];
        var loot2 = Run(brain2, 2000, 3000, far, [new GroundSpot(8, new Point(Center.X - 80, Center.Y))]);
        Assert.Contains(loot2, a => a is KeyUpAction u && u.Key == p2.Keys.Attack);
        Assert.Contains(loot2, a => a is KeyDownAction d && d.Key == p2.Keys.MoveLeft);
    }
}

[Collection("CharacterFolder")]
public class AlwaysLootTests
{
    [Fact]
    public void Items_on_the_must_pick_list_are_picked_whatever_the_other_choices()
    {
        // As in the game's item list: 39006 Cesaret Pelerini (ITEM_USE / USE_SPECIAL), 30038 Kaplan Postu.
        ItemBook.Learn(new ItemInfo(93006, "Cesaret Pelerini", "ITEM_USE", "USE_SPECIAL", 0));
        ItemBook.Learn(new ItemInfo(93038, "Kaplan Postu", "ITEM_MATERIAL", "MATERIAL_LEATHER", 300));
        var p = new BotProfile { LootOther = false, LootEquipment = false, LootAlways = "cesaret pel, Ejderha" };
        Assert.True(BotEngine.WantedLoot(new GroundItem(1, new Vec3(0, 0, 0), 93006, 1), p));   // part of the name, any case
        Assert.False(BotEngine.WantedLoot(new GroundItem(2, new Vec3(0, 0, 0), 93038, 1), p));  // "other" is off
        p.LootAlways = "";
        // A special usable item is a reward now: picked up anyway (the user: rewards and specials always) …
        Assert.True(BotEngine.WantedLoot(new GroundItem(1, new Vec3(0, 0, 0), 93006, 1), p));
        // … unless ticked "At" or "Alma".
        p.LootThrow = [93006];
        Assert.False(BotEngine.WantedLoot(new GroundItem(1, new Vec3(0, 0, 0), 93006, 1), p));
    }

    [Fact]
    public void An_item_above_the_highest_level_is_not_picked_up_for_its_bonuses()
    {
        ItemBook.Learn(new ItemInfo(95021, "Xqw Otuz+0", "ITEM_ARMOR", "ARMOR_NECK", 500, 30, "NONE"));
        ItemBook.Learn(new ItemInfo(95022, "Xqw Otuzdört+0", "ITEM_ARMOR", "ARMOR_NECK", 500, 34, "NONE"));
        var p = new BotProfile { LootYang = false, LootOther = false, LootEquipment = false, LootEquipmentMinGold = 3000, LootOwnClass = false,
            LootBonuses = [new BonusWant { Type = 10, Min = 1000 }], LootBonusMaxLevel = 30 };
        Assert.True(BotEngine.WantedLoot(new GroundItem(1, default, 95021), p));
        Assert.False(BotEngine.WantedLoot(new GroundItem(1, default, 95022), p));
        p.LootBonusMaxLevel = 0; // no limit
        Assert.True(BotEngine.WantedLoot(new GroundItem(1, default, 95022), p));
        // What is in the bag to sell counts as yang for the potions.
        Assert.Equal(200, BotEngine.SaleValue([new InventoryItem(12, 95021, 1), new InventoryItem(13, 95022, 2), new InventoryItem(14, 95021, 1)], i => i.Slot != 12 || i.Vnum != 95021 ? i.Vnum == 95022 : false));
    }

    [Fact]
    public void A_warrior_picks_up_only_what_a_warrior_wears()
    {
        // The user: no daggers, fans, bells or bows for a warrior; accessories fit everybody.
        ItemBook.Learn(new ItemInfo(95001, "Büyük Balta+0", "ITEM_WEAPON", "WEAPON_TWO_HANDED", 20000));
        ItemBook.Learn(new ItemInfo(95002, "Okyanus Yelpazesi+0", "ITEM_WEAPON", "WEAPON_FAN", 20000));
        ItemBook.Learn(new ItemInfo(95003, "Şanslı Bıçak+0", "ITEM_WEAPON", "WEAPON_DAGGER", 20000));
        ItemBook.Learn(new ItemInfo(95004, "Abanoz Küpe+0", "ITEM_ARMOR", "ARMOR_EAR", 20000));
        ItemBook.Learn(new ItemInfo(95005, "Aslan Plaka Zırh+0", "ITEM_ARMOR", "ARMOR_BODY", 20000));
        ItemBook.Learn(new ItemInfo(95006, "Sema Elbisesi+0", "ITEM_ARMOR", "ARMOR_BODY", 20000));
        Assert.True(Loot.FitsClass(95001, "warrior"));
        Assert.False(Loot.FitsClass(95002, "warrior"));
        Assert.False(Loot.FitsClass(95003, "warrior"));
        Assert.True(Loot.FitsClass(95004, "warrior"));
        Assert.True(Loot.FitsClass(95005, "warrior"));
        Assert.False(Loot.FitsClass(95006, "warrior"));
        // A sura's suit is called "… Zırh" too (a made-up name: the item book is shared with the name reading tests).
        ItemBook.Learn(new ItemInfo(11600, "Xqw Zırh Wqx+0", "ITEM_ARMOR", "ARMOR_BODY", 600, 9, "ANTI_MUSA | ANTI_ASSASSIN | ANTI_MUDANG | ANTI_WOLFMAN"));
        Assert.False(Loot.FitsClass(11600, "warrior"));
        Assert.True(Loot.FitsClass(11600, "sura"));
        Assert.True(Loot.FitsClass(95002, "shaman"));
        Assert.True(Loot.FitsClass(95003, ""));          // class not known yet: as before
        Assert.Equal("warrior", Loot.ClassOf("Warrior_C"));
        Assert.Equal("ninja", Loot.ClassOf("Ninja2_C"));
    }

    [Fact]
    public void Boxes_keys_books_and_specials_are_rewards()
    {
        ItemBook.Learn(new ItemInfo(95010, "Gümüş Define Sandığı", "ITEM_TREASURE_BOX", "0", 0));
        ItemBook.Learn(new ItemInfo(95011, "Kritik İsabet", "ITEM_USE", "USE_AFFECT", 300000));
        ItemBook.Learn(new ItemInfo(95012, "Kırmızı İksir(K)", "ITEM_USE", "USE_POTION", 30));
        ItemBook.Learn(new ItemInfo(95013, "Kırık Porselen", "ITEM_MATERIAL", "MATERIAL_LEATHER", 300));
        Assert.True(Loot.IsReward(95010));
        Assert.True(Loot.IsReward(95011));
        Assert.False(Loot.IsReward(95012)); // potions go by their own choice
        Assert.False(Loot.IsReward(95013)); // materials too
    }

    [Fact]
    public void A_character_file_without_the_upgrade_mark_is_upgraded_even_when_the_SekoBot_settings_were()
    {
        // Seen: the SekoBot's own settings got the mark first, the character's (older) file kept it and was skipped.
        string folder = Path.Combine(Path.GetTempPath(), "sekobot-loot-" + Guid.NewGuid().ToString("N"));
        string before = CharacterSettings.Folder;
        try
        {
            CharacterSettings.Folder = folder;
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Ali.json"), "{\"LootEquipmentMinGold\": 3000, \"LootPick\": [1]}");
            var p = new BotProfile { LootVersion = CharacterSettings.LootUpgrade };
            Assert.True(CharacterSettings.Load("Ali", p));
            Assert.Equal(4000, p.LootEquipmentMinGold);
            Assert.Contains(30010, p.LootPick);
            Assert.Contains("LootVersion", File.ReadAllText(Path.Combine(folder, "Ali.json"))); // saved: not again
        }
        finally
        {
            CharacterSettings.Folder = before;
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void The_loot_upgrade_raises_the_shop_price_and_adds_the_valuable_materials_once()
    {
        var p = new BotProfile { LootEquipmentMinGold = 3000, LootThrow = [30023] };
        Assert.True(CharacterSettings.UpgradeLoot(p));
        Assert.Equal(4000, p.LootEquipmentMinGold);
        Assert.Contains(30010, p.LootPick);           // Ayı Safrası
        Assert.DoesNotContain(30023, p.LootPick);     // ticked "At" by the user: stays so
        int count = p.LootPick.Count;
        Assert.False(CharacterSettings.UpgradeLoot(p));
        Assert.Equal(count, p.LootPick.Count);
    }
}

public class ItemListTests
{
    [Fact]
    public void Ticked_items_are_always_picked_and_skipped_ones_never()
    {
        ItemBook.Learn(new ItemInfo(94001, "Tahta Bilezik+1", "ITEM_ARMOR", "ARMOR_WRIST", 800));
        ItemBook.Learn(new ItemInfo(94002, "Kaplan Postu", "ITEM_MATERIAL", "MATERIAL_LEATHER", 300));
        var p = new BotProfile { LootEquipment = false, LootOther = true, LootPick = [94001], LootSkip = [94002] };
        Assert.True(BotEngine.WantedLoot(new GroundItem(1, new Vec3(0, 0, 0), 94001, 1), p));   // equipment off, but ticked
        Assert.False(BotEngine.WantedLoot(new GroundItem(2, new Vec3(0, 0, 0), 94002, 1), p));  // "other" on, but "Alma"
        Assert.True(BotEngine.WantedLoot(new GroundItem(3, new Vec3(0, 0, 0), 1, 40), p));      // yang as before
    }

    [Theory]
    [InlineData("ITEM_USE", "USE_POTION", "İksir")]
    [InlineData("ITEM_ARMOR", "ARMOR_EAR", "Takı")]
    [InlineData("ITEM_MATERIAL", "MATERIAL_LEATHER", "Malzeme")]
    [InlineData("ITEM_UNIQUE", "", "Özel")]
    public void Item_types_read_in_turkish(string type, string sub, string name) =>
        Assert.Equal(name, SekoBot.UI.ItemListForm.TypeName(new ItemInfo(1, "x", type, sub, 0)));
}

public class SpecialDropTests
{
    private static List<BotAction> Run(bool special, double untilMs = 3000)
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = true, PullGroups = false };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        var center = new Point(960, 540);
        // A tiger hitting us on the right; the card lying 5 m to the left.
        TargetInfo[] attacker = [new(30, new Point(center.X + 40, center.Y), 90, 130, 365, 400, 585, 56, false, AttacksMe: true)];
        var actions = new List<BotAction>();
        for (double t = 0; t < untilMs; t += 100)
            actions.AddRange(brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), 1920, 1080, 1, 1, 0, 1)
            {
                Targets = attacker, Attackers = [attacker[0].Spot], MobCandidates = [attacker[0].Spot], Walking = true, AttackPower = 189,
                Drops = [new GroundSpot(7, new Point(center.X - 300, center.Y), special)],
            }));
        return actions;
    }

    [Fact]
    public void A_special_item_is_fetched_even_while_a_mob_hits_us()
    {
        var actions = Run(special: true);
        Assert.Contains(actions, a => a is KeyDownAction d && d.Key == Keys.A);          // walks left to the card
        Assert.Contains(actions, a => a is NoteAction n && n.Text.Contains("Özel eşya"));
        var plain = Run(special: false);
        Assert.DoesNotContain(plain, a => a is KeyDownAction d && d.Key == Keys.A);      // a plain item waits for the fight
    }

    [Fact]
    public void A_special_item_out_of_reach_is_given_up_after_twenty_seconds_of_trying()
    {
        var actions = Run(special: true, untilMs: 25_000);
        Assert.Contains(actions, a => a is NoteAction n && n.Text.Contains("ulaşılamadı"));
        Assert.DoesNotContain(Run(special: true, untilMs: 15_000), a => a is NoteAction n && n.Text.Contains("ulaşılamadı"));
    }
}

public class JunkCloserTests
{
    private static readonly Point Center = new(960, 540);

    private static List<BotAction> Run(Point wanted, Point junk, bool special = false)
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = true, PullGroups = false };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        var all = new List<BotAction>();
        for (double t = 0; t < 2000; t += 100)
            all.AddRange(brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), 1920, 1080, 1, 1, 0, 1)
                { Drops = [new GroundSpot(7, wanted, Special: special)], Junk = [junk], Walking = true, AttackPower = 189 }));
        return all;
    }

    [Fact]
    public void The_pickup_key_waits_while_an_unwanted_item_lies_closer()
    {
        // The key takes the closest item: with cheap armour closer, step onto the wanted one first.
        var closer = Run(new Point(Center.X + 40, Center.Y), new Point(Center.X + 15, Center.Y));
        Assert.DoesNotContain(closer, a => a is KeyTapAction k && k.Key == Keys.Z);
        Assert.Contains(closer, a => a is KeyDownAction d && d.Key == Keys.D);
        // The unwanted one farther away: picked up right away.
        var farther = Run(new Point(Center.X + 15, Center.Y), new Point(Center.X + 45, Center.Y));
        Assert.Contains(farther, a => a is KeyTapAction k && k.Key == Keys.Z);
    }

    [Fact]
    public void An_unwanted_item_lying_on_top_of_the_wanted_one_does_not_make_it_circle()
    {
        // Seen in the game: the bot turned round and round there. A special item: both are taken (the junk thrown later).
        var onTop = Run(new Point(Center.X + 40, Center.Y), new Point(Center.X + 32, Center.Y + 5), special: true);
        Assert.Contains(onTop, a => a is KeyTapAction k && k.Key == Keys.Z);
        // An ordinary one (yang, a potion, a weapon to look at): left — no junk into the bag (the user: daggers,
        // fans and bows came in this way, the bag emptied every 7 minutes).
        var ordinary = Run(new Point(Center.X + 40, Center.Y), new Point(Center.X + 32, Center.Y + 5));
        Assert.DoesNotContain(ordinary, a => a is KeyTapAction k && k.Key == Keys.Z);
    }

    [Fact]
    public void Junk_closer_for_long_the_key_is_pressed_anyway()
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = true, PullGroups = false };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        double firstZ = -1;
        // The character never gets past the unwanted one (it stays closer, as the screen is seen).
        for (double t = 0; t < 4000 && firstZ < 0; t += 100)
            if (brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), 1920, 1080, 1, 1, 0, 1)
                    { Drops = [new GroundSpot(7, new Point(Center.X + 50, Center.Y), Special: true)], Junk = [new Point(Center.X + 5, Center.Y)], Walking = true, AttackPower = 189 })
                .Any(a => a is KeyTapAction k && k.Key == Keys.Z))
                firstZ = t;
        Assert.InRange(firstZ, Brain.JunkStepMaxMs, 4000);    // a special item: tried to step past first, then took both
    }

    [Fact]
    public void Junk_closer_for_long_an_ordinary_item_is_left()
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = true, PullGroups = false };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        var all = new List<BotAction>();
        for (double t = 0; t < 6000; t += 100)
            all.AddRange(brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), 1920, 1080, 1, 1, 0, 1)
                { Drops = [new GroundSpot(7, new Point(Center.X + 50, Center.Y))], Junk = [new Point(Center.X + 5, Center.Y)], Walking = true, AttackPower = 189 }));
        Assert.DoesNotContain(all, a => a is KeyTapAction k && k.Key == Keys.Z);
    }

    private static GameState Scene(double t, GroundSpot drop, Point junk, Vec3? me = null, double? junkMetres = null) =>
        new(TimeSpan.FromMilliseconds(t), 1920, 1080, 1, 1, 0, 1)
        { Drops = [drop], Junk = [junk], Walking = true, AttackPower = 189, Position = me, JunkNearMetres = junkMetres };

    [Fact]
    public void Junk_near_but_farther_than_the_item_does_not_make_it_step_round_the_item()
    {
        // 2026-11-30: any junk within 3 m made it step right onto the item, and it circled round it.
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = true, PullGroups = false };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        var all = new List<BotAction>();
        for (double t = 0; t < 1000; t += 100)
            all.AddRange(brain.Tick(Scene(t, new GroundSpot(7, new Point(Center.X + 15, Center.Y)), new Point(Center.X + 45, Center.Y), junkMetres: 2)));
        Assert.Contains(all, a => a is KeyTapAction k && k.Key == Keys.Z);
    }

    [Fact]
    public void Standing_on_the_item_by_memory_it_is_picked_up()
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = true, PullGroups = false };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        var me = new Vec3(10000, 10000, 0);
        var all = new List<BotAction>();
        // The screen still shows the junk a little closer; memory says the character stands on the item.
        for (double t = 0; t < 1000; t += 100)
            all.AddRange(brain.Tick(Scene(t, new GroundSpot(7, new Point(Center.X + 50, Center.Y), At: me with { X = me.X + 30 }), new Point(Center.X + 5, Center.Y), me)));
        Assert.Contains(all, a => a is KeyTapAction k && k.Key == Keys.Z);
    }

    [Fact]
    public void An_item_left_twice_for_junk_is_not_gone_back_to_again_and_again()
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = true, PullGroups = false };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        int early = 0, late = 0;
        for (double t = 0; t < 70_000; t += 100)
        {
            brain.Tick(Scene(t, new GroundSpot(7, new Point(Center.X + 50, Center.Y)), new Point(Center.X + 5, Center.Y)));
            if (brain.Phase == BotPhase.Looting)
            {
                if (t < 30_000) early++;
                else late++;
            }
        }
        Assert.True(early > 0);
        Assert.Equal(0, late);   // before: back to it every 20 s
    }
}

public class ItemListGroupTests
{
    [Fact]
    public void Levels_of_an_item_are_one_row()
    {
        Assert.Equal("Ağıt Plaka Zırh", SekoBot.UI.ItemListForm.BaseName("Ağıt Plaka Zırh+0"));
        Assert.Equal("Ağıt Plaka Zırh", SekoBot.UI.ItemListForm.BaseName("Ağıt Plaka Zırh +9"));
        Assert.Equal("Cesaret Pelerini", SekoBot.UI.ItemListForm.BaseName("Cesaret Pelerini"));
        Assert.Equal("Ayı Safrası+", SekoBot.UI.ItemListForm.BaseName("Ayı Safrası+"));   // a different item, no level
    }
}

/// <summary>Attack off: the character only gathers what lies around (someone else kills).</summary>
public class LootOnlyTests
{
    private static readonly Point Center = new(960, 540);

    private static List<BotAction> Run(BotProfile p, Func<double, GameState, GameState> scene, double ms = 3000)
    {
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        var actions = new List<BotAction>();
        for (double t = 0; t < ms; t += 100)
            actions.AddRange(brain.Tick(scene(t, new GameState(TimeSpan.FromMilliseconds(t), 1920, 1080, 1, 1, 0, 1) { Walking = true, AttackPower = 189, MpPoints = 1000 })));
        return actions;
    }

    [Fact]
    public void Nothing_is_hit_not_even_a_mob_that_attacks()
    {
        var p = new BotProfile { Attack = false, LeashMeters = 0, PickUpDrops = true };
        TargetInfo[] mobs = [new(5, new Point(Center.X + 45, Center.Y), 90, 130, 365, 600, 600, 50, false, AttacksMe: true),
                             new(6, new Point(Center.X + 300, Center.Y), 600, 130, 365, 600, 600, 50, false, false, 20)];
        var skill = new SkillSlot(Keys.F1, "Hava kılıcı", SkillKind.Buff, 168, 49, 94, Wait: 0);
        var actions = Run(p, (_, s) => s with { Targets = mobs, Skills = [skill] });
        Assert.DoesNotContain(actions, a => a is KeyDownAction d && d.Key == p.Keys.Attack);
        Assert.DoesNotContain(actions, a => a is KeyTapAction k && k.Key == Keys.F1);
        Assert.Contains(actions.OfType<NoteAction>(), n => n.Text.Contains("Saldırı kapalı"));
    }

    [Fact]
    public void What_lies_around_is_walked_to_and_picked_up()
    {
        var p = new BotProfile { Attack = false, LeashMeters = 0, PickUpDrops = true };
        var actions = Run(p, (t, s) => s with { Drops = t < 1500 ? [new GroundSpot(7, new Point(Center.X - 300, Center.Y))] : [new GroundSpot(7, Center)] });
        Assert.Contains(actions, a => a is KeyDownAction d && d.Key == p.Keys.MoveLeft);
        Assert.Contains(actions, a => a is KeyTapAction k && k.Key == p.Keys.Pickup);
    }

    [Fact]
    public void Nothing_on_the_ground_it_stands_still_instead_of_looking_for_mobs()
    {
        var p = new BotProfile { Attack = false, LeashMeters = 0, PickUpDrops = true };
        var actions = Run(p, (_, s) => s, 5000);
        Assert.DoesNotContain(actions, a => a is KeyDownAction d && (d.Key == p.Keys.MoveForward || d.Key == p.Keys.MoveLeft || d.Key == p.Keys.MoveRight));
    }
}

/// <summary>Gathering behind the character that kills (same group).</summary>
[Collection("CharacterFolder")]
public class FollowTests
{
    private static readonly Point Center = new(960, 540);

    [Fact]
    public void The_one_named_or_else_the_nearest_own_character_is_followed()
    {
        string old = CharacterSettings.Folder;
        string dir = Path.Combine(Path.GetTempPath(), "sekobot-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            CharacterSettings.Folder = dir;
            File.WriteAllText(Path.Combine(dir, "KAiZER06.json"), "{}");
            File.WriteAllText(Path.Combine(dir, "IMEDUSA06.json"), "{}");
            var me = new Vec3(0, 0, 0);
            OtherPlayer[] players = [new("Yabanci", false, new Vec3(100, 0, 0)), new("KAiZER06", false, new Vec3(900, 0, 0)),
                                     new("IMEDUSA06", false, new Vec3(50, 0, 0))];
            Assert.Equal("KAiZER06", BotEngine.FollowWho(players, me, "IMEDUSA06", "")?.Name);   // not itself, not a stranger
            Assert.Equal("Yabanci", BotEngine.FollowWho(players, me, "IMEDUSA06", "yabanci")?.Name);
            Assert.Null(BotEngine.FollowWho(players, me, "IMEDUSA06", "Baskasi"));
            Assert.Null(BotEngine.FollowWho([], me, "IMEDUSA06", ""));
        }
        finally
        {
            CharacterSettings.Folder = old;
            Directory.Delete(dir, true);
        }
    }

    private static List<BotAction> Run(Vec3 leader, double ms = 2000, GroundSpot[]? drops = null)
    {
        var p = new BotProfile { Attack = false, LeashMeters = 30, PickUpDrops = true };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        var camera = new CameraView(new Vec3(0, 0, 1000), -90, 0, 0, 90);
        var actions = new List<BotAction>();
        for (double t = 0; t < ms; t += 100)
            actions.AddRange(brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), 1920, 1080, 1, 1, 0, 1)
            {
                Walking = true, Position = new Vec3(0, 0, 0), Camera = camera, Follow = ("KAiZER06", leader), Drops = drops ?? [],
            }));
        return actions;
    }

    [Fact]
    public void It_walks_after_the_killer_and_stays_with_it()
    {
        var far = Run(new Vec3(1200, 0, 0));
        Assert.Contains(far, a => a is KeyDownAction);
        Assert.Contains(far.OfType<NoteAction>(), n => n.Text.Contains("KAiZER06 takip ediliyor"));
        var near = Run(new Vec3(150, 0, 0));
        var keys = new BotProfile().Keys;
        Assert.DoesNotContain(near, a => a is KeyDownAction d && (d.Key == keys.MoveForward || d.Key == keys.MoveBack || d.Key == keys.MoveLeft || d.Key == keys.MoveRight));
    }
}

/// <summary>Gathering behind the group's killer: its items are taken once the game frees them.</summary>
public class NotOursWaitTests
{
    [Fact]
    public void The_killers_item_is_taken_once_it_is_free()
    {
        var p = new BotProfile { Attack = false, LeashMeters = 0, PickUpDrops = true };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        var center = new Point(960, 540);
        var taps = new List<double>();
        var notes = new List<string>();
        bool told = false;
        for (double t = 0; t < 40_000; t += 100)
        {
            var actions = brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), 1920, 1080, 1, 1, 0, 1)
                { Walking = true, Drops = [new GroundSpot(7, center)] });
            notes.AddRange(actions.OfType<NoteAction>().Select(n => n.Text));
            if (actions.Any(a => a is KeyTapAction k && k.Key == p.Keys.Pickup))
            {
                taps.Add(t);
                if (t < 30_000 && !told)
                {
                    brain.GameSaid(1, 0);       // "toplayamazsın": the killer's
                    told = true;
                }
            }
        }
        Assert.Contains(notes, n => n.Contains("herkese açılınca"));
        Assert.DoesNotContain(taps, t => t > 2000 && t < 30_000);  // left alone meanwhile
        Assert.Contains(taps, t => t >= 32_000);                     // then taken
    }
}

public class FollowGuardTests
{
    [Fact]
    public void Attacked_while_gathering_it_runs_to_the_killer_not_away()
    {
        var p = new BotProfile { Attack = false, LeashMeters = 30, PickUpDrops = true };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        var camera = new CameraView(new Vec3(0, 0, 1000), -90, 0, 0, 90);
        // The killer 3 m away (close enough without mobs); a mob on us, HP low.
        TargetInfo[] mob = [new(5, new Point(1005, 540), 90, 130, 365, 600, 600, 50, false, AttacksMe: true) { Position = new Vec3(90, 0, 0) }];
        var actions = new List<BotAction>();
        for (double t = 0; t < 2000; t += 100)
            actions.AddRange(brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), 1920, 1080, 0.25, 1, 0, 1)
            {
                Walking = true, Position = new Vec3(0, 0, 0), Camera = camera, Follow = ("UNiCORN06", new Vec3(-300, 0, 0)), Targets = mob,
            }));
        Assert.Contains(actions.OfType<NoteAction>(), n => n.Text.Contains("yanına gidiliyor"));
        Assert.DoesNotContain(actions, a => a is KeyDownAction d && d.Key == p.Keys.Attack);
    }
}

/// <summary>The game says whose an item on the ground is (read from memory).</summary>
public class DropOwnerTests
{
    [Fact]
    public void Someone_elses_item_is_not_walked_to_until_it_is_free()
    {
        var p = new BotProfile { LootYang = true, LootOther = true, PickUpDrops = true };
        var me = new Vec3(10000, 10000, 1800);
        var camera = new CameraView(me with { Z = me.Z + 1000 }, -90, 0, 0, 90);
        var world = new WorldSnapshot(me, camera, [], 0, "c3",
            Drops: [new GroundItem(1, new Vec3(10100, 10000, 1800), 1, 50, Takeable: true),                     // ours
                    new GroundItem(2, new Vec3(10000, 10100, 1800), 1, 80, Takeable: false, Owner: "Ismira16"), // theirs
                    new GroundItem(3, new Vec3(9900, 10000, 1800), 1, 30)]);                                   // not known
        var view = BotEngine.MemoryView(world, p, 1920, 1080)!.Value;
        Assert.Equal([1L, 3L], view.Drops.Select(d => d.Id).Order());
        Assert.Single(view.Junk);                                        // theirs: the pickup key must not take it
    }
}
