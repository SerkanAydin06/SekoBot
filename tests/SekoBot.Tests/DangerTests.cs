using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Memory;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

public class DangerTests
{
    private static readonly Point Center = new(960, 540);

    private static TargetInfo Mob(int id, int dx, double distance, bool attacks, bool priority = false) =>
        new(id, new Point(Center.X + dx, Center.Y), distance, 130, 365, 400, 585, 56, priority, AttacksMe: attacks);

    private static GameState State(double ms, double hp, TargetInfo[] targets) =>
        new(TimeSpan.FromMilliseconds(ms), 1920, 1080, hp, 1, 0, 1)
        {
            Targets = targets, Walking = true, AttackPower = 189, HpPotionsLeft = 500,
            MobCandidates = [.. targets.Select(t => t.Spot)], Attackers = [.. targets.Where(t => t.AttacksMe).Select(t => t.Spot)],
        };

    private static (Brain, BotProfile) Ready()
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PullGroups = false, Breaks = false };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        return (brain, p);
    }

    [Fact]
    public void Low_hp_with_many_on_us_runs_away_then_comes_back()
    {
        var (brain, p) = Ready();
        TargetInfo[] four = [Mob(1, 60, 90, true), Mob(2, 70, 95, true), Mob(3, 80, 100, true), Mob(4, 50, 85, true)];
        for (double t = 0; t < 1000; t += 100)
            brain.Tick(State(t, 0.8, four));
        var run = new List<BotAction>();
        for (double t = 1000; t < 3000; t += 100)
            run.AddRange(brain.Tick(State(t, 0.25, four)));
        Assert.Contains(run, a => a is NoteAction n && n.Text.Contains("Tehlike"));
        Assert.Contains(run, a => a is KeyDownAction d && d.Key == p.Keys.MoveLeft);      // away from them (they're on the right)
        Assert.Contains(run, a => a is KeyUpAction u && u.Key == p.Keys.Attack);
        Assert.Contains(run, a => a is KeyTapAction k && k.Key == p.Keys.HpPotion);       // still drinking
        var back = new List<BotAction>();
        for (double t = 3000; t < 4000; t += 100)
            back.AddRange(brain.Tick(State(t, 0.65, four)));
        Assert.Contains(back, a => a is NoteAction n && n.Text.Contains("toparlandı"));
        Assert.Contains(back, a => a is KeyDownAction d && d.Key == p.Keys.Attack);
    }

    private static TargetInfo[] Many(int count) => [.. Enumerable.Range(1, count).Select(i => Mob(i, 50 + i * 5, 80 + i * 3, true))];

    [Fact]
    public void Home_from_a_trip_with_mobs_behind_it_gets_away_earlier()
    {
        // 2026-12-20 04:28: home from the sale with HP at 41 % and 8 mobs after it: fought, dead in 5 s.
        foreach (bool back in new[] { true, false })
        {
            var (brain, _) = Ready();
            brain.Tick(State(0, 1, []));
            if (back)
                brain.BackFromTrip();
            var actions = new List<BotAction>();
            for (double t = 100; t < 1500; t += 100)
                actions.AddRange(brain.Tick(State(t, 0.41, Many(8))));
            Assert.Equal(back, actions.Any(a => a is NoteAction n && n.Text.Contains("Tehlike")));
        }
    }

    [Fact]
    public void In_danger_again_it_waits_for_more_hp()
    {
        var (brain, _) = Ready();
        List<string> Run(double from, double to, double hp, int mobs)
        {
            var notes = new List<string>();
            for (double t = from; t < to; t += 100)
                notes.AddRange(brain.Tick(State(t, hp, Many(mobs))).OfType<NoteAction>().Select(n => n.Text));
            return notes;
        }
        Assert.Contains(Run(0, 1000, 0.25, 4), n => n.Contains("Tehlike"));
        var first = Run(1000, 2000, 0.65, 4);
        Assert.Contains(first, n => n.Contains("toparlandı"));
        Assert.DoesNotContain(first, n => n.Contains("2. tehlike"));
        Assert.Contains(Run(30_000, 31_000, 0.25, 4), n => n.Contains("Tehlike"));
        Assert.DoesNotContain(Run(31_000, 32_000, 0.65, 4), n => n.Contains("toparlandı"));
        Assert.Contains(Run(32_000, 33_000, 0.85, 4), n => n.Contains("2. tehlike"));
        // Careful for a while: away with more HP left.
        Assert.Contains(Run(40_000, 41_000, 0.45, 6), n => n.Contains("Tehlike"));
        // Much later one alone is an ordinary one again.
        Run(41_000, 42_000, 0.9, 6);
        Run(300_000, 301_000, 0.25, 4);
        Assert.DoesNotContain(Run(301_000, 302_000, 0.65, 4), n => n.Contains(". tehlike"));
    }

    [Fact]
    public void Revived_among_mobs_it_gets_away_and_the_running_before_death_does_not_count()
    {
        var (brain, _) = Ready();
        for (double t = 0; t < 1000; t += 100)
            brain.Tick(State(t, 0.2, Many(4)));                       // running away
        for (double t = 1000; t < 24_000; t += 100)
            brain.Tick(State(t, 0, []) with { Dead = true });
        var actions = new List<BotAction>();
        for (double t = 24_000; t < 26_000; t += 100)
            actions.AddRange(brain.Tick(State(t, 0.3, Many(2))));
        Assert.DoesNotContain(actions, a => a is NoteAction n && n.Text.Contains("işe yaramadı"));
        Assert.Contains(actions, a => a is NoteAction n && n.Text.Contains("Tehlike"));
    }

    [Fact]
    public void On_a_trip_with_mobs_behind_it_drinks_earlier()
    {
        foreach (int behind in new[] { 0, 3 })
        {
            var (brain, p) = Ready();
            var actions = new List<BotAction>();
            for (double t = 0; t < 2000; t += 100)
                actions.AddRange(brain.PotionTick(State(t, 0.75, Many(behind))));
            Assert.Equal(behind > 0, actions.Any(a => a is KeyTapAction k && k.Key == p.Keys.HpPotion));
        }
    }

    [Fact]
    public void Low_hp_against_one_or_two_keeps_fighting()
    {
        var (brain, _) = Ready();
        var actions = new List<BotAction>();
        for (double t = 0; t < 2000; t += 100)
            actions.AddRange(brain.Tick(State(t, 0.2, [Mob(1, 60, 90, true), Mob(2, 70, 95, true)])));
        Assert.DoesNotContain(actions, a => a is NoteAction n && n.Text.Contains("Tehlike"));
    }

    [Fact]
    public void A_stone_it_cannot_get_closer_to_is_left_for_a_while()
    {
        var (brain, _) = Ready();
        var stone = Mob(9, 500, 1170, false, priority: true);   // 11.7 m away, the distance never shrinks
        var notes = new List<string>();
        for (double t = 0; t < 12_000; t += 100)
            notes.AddRange(brain.Tick(State(t, 1, [stone])).OfType<NoteAction>().Select(n => n.Text));
        Assert.Contains(notes, n => n.Contains("yaklaşılamıyor; bir süre bırakıldı"));
        // Getting closer step by step is fine.
        var (brain2, _) = Ready();
        var notes2 = new List<string>();
        for (double t = 0; t < 12_000; t += 100)
            notes2.AddRange(brain2.Tick(State(t, 1, [Mob(9, 500, 1170 - t / 10, false, priority: true)])).OfType<NoteAction>().Select(n => n.Text));
        Assert.DoesNotContain(notes2, n => n.Contains("bir süre bırakıldı"));
    }

    [Fact]
    public void No_break_with_mobs_all_around()
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PullGroups = false, Breaks = true, BreakEveryMin = 1 };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        TargetInfo[] around = [Mob(1, 200, 600, false), Mob(2, 220, 700, false), Mob(3, 240, 800, false)];
        var notes = new List<string>();
        for (double t = 0; t < 120_000; t += 200)
            notes.AddRange(brain.Tick(State(t, 1, around) with { Targets = around, MobCandidates = [] }).OfType<NoteAction>().Select(n => n.Text));
        Assert.DoesNotContain(notes, n => n.Contains("Kısa mola"));
    }
}

public class NoteFilterTests
{
    [Fact]
    public void Routine_notes_are_written_once_warnings_always()
    {
        var filter = new NoteFilter();
        TimeSpan S(double s) => TimeSpan.FromSeconds(s);
        Assert.True(filter.ShouldWrite("Gruplar toplanıyor (her üçlüden birine vurulup peşe takılıyor).", S(0)));
        Assert.True(filter.ShouldWrite("Bu bölgede başka grup yok; toplanan 3 mob kesiliyor.", S(8)));
        Assert.False(filter.ShouldWrite("Gruplar toplanıyor (her üçlüden birine vurulup peşe takılıyor).", S(9)));
        Assert.False(filter.ShouldWrite("Bu bölgede başka grup yok; toplanan 4 mob kesiliyor.", S(17)));   // only the number differs
        Assert.True(filter.ShouldWrite("Gruba ulaşılamadı; bırakıldı.", S(20)));                          // something else happened
        Assert.True(filter.ShouldWrite("Tehlike: can %25, 4 mob saldırıyor; dövüş bırakılıp uzaklaşılıyor.", S(30)));
        Assert.True(filter.ShouldWrite("Tehlike: can %22, 5 mob saldırıyor; dövüş bırakılıp uzaklaşılıyor.", S(40)));
        // Each change of the number gathered, however soon after the last (2027-01-02: 14, then 16 in the log).
        foreach (int cap in new[] { 14, 15, 16 })
            Assert.True(filter.ShouldWrite($"İki dövüş üst üste rahat geçti (can en az %90); artık en fazla {cap} mob toplanacak.", S(40 + cap)));
        Assert.True(filter.ShouldWrite("7 mobla can %39'e düştü; bundan sonra en fazla 5 mob toplanacak.", S(60)));
        Assert.True(filter.ShouldWrite("6 mobla can %38'e düştü; bundan sonra en fazla 4 mob toplanacak.", S(80)));
        Assert.True(filter.ShouldWrite("Gruplar toplanıyor (her üçlüden birine vurulup peşe takılıyor).", S(301)));  // after 5 minutes
    }
}

public class MetinLevelTests
{
    private static WorldMob Stone(int level) => new(1, 8003, "Savaş Metini", level, 34050, 34050, new Vec3(0, 0, 0), IsMetin: true);

    [Fact]
    public void Stones_far_below_our_level_are_cut_too()
    {
        // The user: "even at a low level, cut the stones" (they were left 6+ levels below the character).
        var p = new BotProfile { Metins = MetinMode.Prefer };
        Assert.True(BotEngine.Wanted(Stone(15), p, level: 26));
        Assert.True(BotEngine.Wanted(Stone(25), p, level: 20));
        Assert.True(BotEngine.Wanted(Stone(5), p));
        p.Metins = MetinMode.Skip;
        Assert.False(BotEngine.Wanted(Stone(25), p, level: 20));
    }
}

public class FarAttackerTests
{
    [Fact]
    public void A_mob_marked_as_attacking_but_far_away_is_not_an_attacker()
    {
        var me = new Vec3(20000, 18000, 900);
        var camera = new CameraView(me with { Z = me.Z + 1000 }, -90, 0, 0, 90);
        var far = new WorldMob(1, 101, "Aç Yaban Domuzu", 7, 198, 198, me with { X = me.X + 2000 }, AttacksMe: true);
        var near = new WorldMob(2, 101, "Kaplan", 18, 300, 585, me with { X = me.X + 100 }, AttacksMe: true);
        var world = new WorldSnapshot(me, camera, [far, near], 0, "c2");
        var view = BotEngine.MemoryView(world, new BotProfile(), 1920, 1080)!.Value;
        Assert.Equal([2], view.Targets.Where(t => t.AttacksMe).Select(t => t.Id));
        Assert.Single(view.Attackers);
    }

    [Fact]
    public void The_launcher_is_not_taken_for_the_game()
    {
        Assert.False(SekoBot.Capture.WindowService.IsGameTitle("Metin2f Patcher v0.1"));
        Assert.True(SekoBot.Capture.WindowService.IsGameTitle("Mobile2 Global"));
    }
}

public class DumpSpotTests
{
    [Fact]
    public void Where_items_were_thrown_its_items_and_quiet_mobs_are_left_alone()
    {
        var me = new Vec3(20000, 18000, 900);
        var camera = new CameraView(me with { Z = me.Z + 1000 }, -90, 0, 0, 90);
        var quiet = new WorldMob(1, 101, "Kaplan", 18, 300, 585, me with { X = me.X + 200 });
        var hitting = new WorldMob(2, 101, "Kaplan", 18, 300, 585, me with { X = me.X + 100 }, AttacksMe: true);
        GroundItem[] drops = [new(7, me with { Y = me.Y + 150 }, 1, 50)];
        var world = new WorldSnapshot(me, camera, [quiet, hitting], 0, "c2") { Drops = drops };
        var p = new BotProfile { PickUpDrops = true, LootYang = true };
        var normal = BotEngine.MemoryView(world, p, 1920, 1080)!.Value;
        Assert.Equal(2, normal.Targets.Count);
        Assert.Single(normal.Drops);
        var avoiding = BotEngine.MemoryView(world, p, 1920, 1080, avoid: me)!.Value;
        Assert.Equal([2], avoiding.Targets.Select(t => t.Id)); // the attacker is still fought
        Assert.Empty(avoiding.Drops);
        Assert.Single(avoiding.Junk);                          // and the pickup key isn't pressed by it
    }

    [Fact]
    public void A_chest_where_items_were_thrown_is_still_picked_up()
    {
        // 2026-12-20 08:10: the junk thrown away next to an axe there had been no room for; the axe left as one of the pile.
        ItemBook.Learn(new ItemInfo(95093, "Deneme Sandığı", "ITEM_TREASURE_BOX", "", 0));
        var me = new Vec3(20000, 18000, 900);
        var p = new BotProfile { PickUpDrops = true, LootYang = true, LootRewards = true };
        Assert.False(BotEngine.Dumped(new GroundItem(8, me, 95093, 1), p, me));
        Assert.True(BotEngine.Dumped(new GroundItem(7, me, 1, 50), p, me));
        p.LootThrow.Add(95093); // the user throws these away: part of the pile
        Assert.True(BotEngine.Dumped(new GroundItem(8, me, 95093, 1), p, me));
    }
}
