using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Memory;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

public class SpawnGroupTests
{
    private static WorldMob Mob(int id, double x, double y, bool metin = false) =>
        new(id, 101, "Ayı", 5, 100, 100, new Vec3(x, y, 0), IsMetin: metin);

    [Fact]
    public void Mobs_with_neighbouring_numbers_standing_together_are_one_group()
    {
        // As seen in the game: Aç Ayı 1880–1882 together, Kaplan 1868–1870 together.
        var groups = BotEngine.SpawnGroups(
        [
            Mob(1880, 13451, 8946), Mob(1881, 13208, 8879), Mob(1882, 13378, 8602),
            Mob(1868, 13057, 8108), Mob(1869, 12362, 7756), Mob(1870, 12490, 7941),
            Mob(1883, 20000, 20000),                 // next number but far away: its own group
            Mob(1871, 13000, 8100, metin: true),     // a Metin stone: no group
        ]);
        Assert.Equal(1880, groups[1881]);
        Assert.Equal(1880, groups[1882]);
        Assert.Equal(1868, groups[1869]);
        Assert.Equal(1868, groups[1870]);
        Assert.Equal(1883, groups[1883]);
        Assert.False(groups.ContainsKey(1871));
    }
}

public class SpawnThreeTests
{
    private static WorldMob Mob(int id, double x, double y) => new(id, 101, "Ayı", 5, 100, 100, new Vec3(x, y, 0));

    [Fact]
    public void Two_threes_side_by_side_are_two_groups()
    {
        // As read in the game: Alfa Gri Kurt 1886–88 right next to Siyah Ayı 1889–91 (1888 and 1889 3 m apart).
        var groups = BotEngine.SpawnGroups(
        [
            Mob(1886, 15035, 9452), Mob(1887, 14479, 9650), Mob(1888, 14183, 9511),
            Mob(1889, 14023, 9208), Mob(1890, 13945, 8976), Mob(1891, 13801, 9171),
            Mob(1880, 13121, 9065), Mob(1881, 12794, 9024), Mob(1882, 13526, 8786),
        ]);
        Assert.Equal(1886, groups[1888]);
        Assert.Equal(1889, groups[1890]);
        Assert.Equal(1889, groups[1891]);
        Assert.NotEqual(groups[1888], groups[1889]);
        Assert.Equal(1880, groups[1882]);
    }

    [Fact]
    public void Works_out_where_the_threes_start()
    {
        // Threes starting one number later (1881–83, 1884–86), the first one's lowest already killed.
        var groups = BotEngine.SpawnGroups(
        [
            Mob(1882, 1000, 1000), Mob(1883, 1100, 1000),
            Mob(1884, 1300, 1000), Mob(1885, 1400, 1050), Mob(1886, 1350, 900),
            Mob(1887, 5000, 5000), Mob(1888, 5100, 5000), Mob(1889, 5000, 5100),
        ]);
        Assert.Equal(1882, groups[1883]);
        Assert.Equal(1884, groups[1886]);
        Assert.NotEqual(groups[1883], groups[1884]);
        Assert.Equal(1887, groups[1889]);
    }
}

public class PullTests
{
    private const int W = 1920, H = 1080;
    private static readonly Point Center = new(W / 2, H / 2);

    private static TargetInfo Mob(int id, int group, int dx, double distance, bool attacks = false, int hp = 305) =>
        new(id, new Point(Center.X + dx, Center.Y), distance, 130, 103, hp, 305, 56, attacks, attacks, group);

    private static (Brain, BotProfile) Ready(int max = 6)
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = false, PullMaxMobs = max };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        return (brain, p);
    }

    private static List<BotAction> Run(Brain brain, double from, double to, TargetInfo[] targets, double hp = 1)
    {
        var actions = new List<BotAction>();
        for (double t = from; t < to; t += 100)
            actions.AddRange(brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), W, H, hp, 1, 0, 1)
                { Targets = targets, Walking = true, AttackPower = 189 }));
        return actions;
    }

    [Fact]
    public void Wakes_one_group_then_goes_for_the_next_then_fights_them_all()
    {
        var (brain, p) = Ready(max: 6);
        // Group A 1 m to the right (in reach), group B 10 m to the left.
        TargetInfo[] a = [Mob(10, 10, 40, 100), Mob(11, 10, 60, 150), Mob(12, 10, 80, 160)];
        TargetInfo[] b = [Mob(20, 20, -500, 1000), Mob(21, 20, -520, 1050), Mob(22, 20, -540, 1100)];
        var hit = Run(brain, 0, 1000, [.. a, .. b]);
        Assert.Contains(hit, x => x is NoteAction n && n.Text.Contains("toplanıyor"));
        Assert.Contains(hit, x => x is KeyDownAction d && d.Key == p.Keys.Attack);

        // Group A comes after us: off to group B (left), not attacking A.
        TargetInfo[] aComing = [Mob(10, 10, 40, 100, attacks: true), Mob(11, 10, 60, 150, attacks: true), Mob(12, 10, 80, 160, attacks: true)];
        var walk = Run(brain, 1000, 2500, [.. aComing, .. b]);
        Assert.Contains(walk, x => x is KeyDownAction d && d.Key == p.Keys.MoveLeft);
        Assert.Contains(walk, x => x is KeyUpAction u && u.Key == p.Keys.Attack);

        // Group B comes too: 6 after us = the limit → fight them all.
        TargetInfo[] bComing = [Mob(20, 20, -40, 100, attacks: true), Mob(21, 20, -60, 120, attacks: true), Mob(22, 20, -80, 140, attacks: true)];
        var fight = Run(brain, 2500, 3500, [.. aComing, .. bComing]);
        Assert.Contains(fight, x => x is NoteAction n && n.Text.Contains("6 mob toplandı"));
        Assert.Equal(BotPhase.Fighting, brain.Phase);
    }

    /// <summary>2026-12-26 23:53: a golden key 20 m away was gone after a minute, 14 mobs gathered in the meantime.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void No_more_groups_are_gathered_while_an_important_item_waits_further_off(bool special, bool gathersOn)
    {
        var (brain, p) = Ready(max: 9);
        p.PickUpDrops = true;
        TargetInfo[] sleeping = [Mob(10, 10, 40, 100), Mob(11, 10, 60, 150), Mob(12, 10, 80, 160)];
        TargetInfo[] coming = [Mob(10, 10, 40, 100, attacks: true), Mob(11, 10, 60, 150, attacks: true), Mob(12, 10, 80, 160, attacks: true)];
        TargetInfo[] next = [Mob(20, 20, -500, 900), Mob(21, 20, -520, 950), Mob(22, 20, -540, 990)];
        Run(brain, 0, 1000, [.. sleeping, .. next]);
        var actions = new List<BotAction>();
        for (double t = 1000; t < 2500; t += 100)
            actions.AddRange(brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), W, H, 1, 1, 0, 1)
            {
                Targets = [.. coming, .. next], Walking = true, AttackPower = 189,
                FarDrops = [new GroundSpot(9, new Point(2900, 540), special, new Vec3(2000, 0, 0), Far: true, Name: "Anahtar", Valuable: !special)],
            }));
        Assert.Equal(gathersOn, actions.Any(x => x is KeyDownAction d && d.Key == p.Keys.MoveLeft));
        Assert.Equal(special, actions.Any(x => x is NoteAction n && n.Text.Contains("Anahtar yerde bekliyor")));
    }

    // Mobs with world positions: the character stands at x = 0; screen x follows world x.
    private static TargetInfo At(int id, int group, double x, double y, int exp = 103, int hp = 305, bool attacks = false) =>
        new(id, new Point(Center.X + (int)(x / 5), Center.Y + (int)(y / 5)), Math.Sqrt(x * x + y * y), 130, exp, hp, hp, 56,
            attacks, attacks, group, new Vec3(x, y, 0));

    [Fact]
    public void Starts_with_the_group_worth_most_then_only_gathers_around_it()
    {
        var (brain, p) = Ready(max: 9);
        p.PullAreaMetres = 8;
        // Cheap bears 3 m to the right; black bears (1500 EXP: far more than the cheap ones, so worth the walk) 10 m to the left.
        TargetInfo[] cheap = [At(10, 10, 300, 0), At(11, 10, 320, 50), At(12, 10, 340, -50)];
        TargetInfo[] black = [At(20, 20, -1000, 0, 1500, 624), At(21, 20, -1020, 50, 1500, 624), At(22, 20, -1040, -50, 1500, 624)];
        var first = Run(brain, 0, 1000, [.. cheap, .. black]);
        Assert.Contains(first, x => x is KeyDownAction d && d.Key == p.Keys.MoveLeft);   // to the black bears
        Assert.DoesNotContain(first, x => x is KeyDownAction d && d.Key == p.Keys.MoveRight);

        // Black bears woken (we're next to them now at x = -900). The cheap bears are 12 m from them:
        // outside the 8 m area, so they're not gathered — fight what came.
        TargetInfo[] blackComing = [At(20, 20, -100, 0, 1500, 624, attacks: true), At(21, 20, -120, 50, 1500, 624, attacks: true),
            At(22, 20, -140, -50, 1500, 624, attacks: true)];
        TargetInfo[] cheapFar = [At(10, 10, 1200, 0), At(11, 10, 1220, 50), At(12, 10, 1240, -50)];
        var next = Run(brain, 1000, 2000, [.. blackComing, .. cheapFar]);
        Assert.Contains(next, x => x is NoteAction n && n.Text.Contains("Bu bölgede başka grup yok"));
        Assert.DoesNotContain(next, x => x is KeyDownAction d && d.Key == p.Keys.MoveRight);
    }

    [Fact]
    public void The_sleeping_rest_of_a_group_that_came_is_gathered_right_away()
    {
        // 2026-12-20 logs: "Bu bölgede başka grup yok; toplanan 1 mob kesiliyor (en yakın uyuyan grup 5 m, az önce bırakılmıştı)".
        var (brain, p) = Ready(max: 9);
        p.PullAreaMetres = 20;
        TargetInfo[] a = [At(10, 10, 100, 0), At(11, 10, 300, 100), At(12, 10, 350, -100)];
        TargetInfo onUs = At(1, 1, 80, 0, attacks: true);
        Run(brain, 0, 1000, [onUs, .. a]);
        // Its first one comes (the group counts as gathered), then is killed; the other two still sleep 3–4 m off.
        Run(brain, 1000, 1500, [onUs, At(10, 10, 100, 0, attacks: true), a[1], a[2]]);
        var next = Run(brain, 1500, 2500, [onUs, a[1], a[2]]);
        Assert.DoesNotContain(next, x => x is NoteAction n && n.Text.Contains("başka grup yok"));
        Assert.Contains(next, x => x is KeyDownAction d && d.Key == p.Keys.MoveRight);
    }

    [Theory]
    [InlineData(1.0, true)]
    [InlineData(0.72, false)] // HP not that good: what is on us first
    public void With_few_after_us_a_group_that_lay_down_again_is_gathered_from_9_m(double hp, bool gathered)
    {
        var (brain, p) = Ready(max: 9);
        p.PullAreaMetres = 20;
        TargetInfo[] a = [At(10, 10, 100, 0), At(11, 10, 300, 100), At(12, 10, 350, -100)];
        TargetInfo onUs = At(1, 1, 80, 0, attacks: true);
        Run(brain, 0, 1000, [onUs, .. a]);
        Run(brain, 1000, 1500, [onUs, At(10, 10, 100, 0, attacks: true), a[1], a[2]]);
        var next = Run(brain, 1500, 2500, [onUs, At(11, 10, 900, 0), At(12, 10, 920, 50)], hp: hp);
        Assert.Equal(gathered, next.Any(x => x is KeyDownAction d && d.Key == p.Keys.MoveRight));
    }

    [Fact]
    public void A_group_the_mobs_on_us_keep_us_from_is_not_called_unreachable()
    {
        var (brain, _) = Ready(max: 9);
        TargetInfo[] all = [At(1, 1, 60, 0, attacks: true), At(20, 20, -500, 0), At(21, 20, -520, 50), At(22, 20, -540, -50)];
        var actions = Run(brain, 0, 8000, all);
        Assert.Contains(actions, x => x is NoteAction n && n.Text.Contains("yolu kapattı") && n.Text.Contains("peşte 1 mob"));
        Assert.DoesNotContain(actions, x => x is NoteAction n && n.Text.Contains("ulaşılamadı"));
    }

    [Fact]
    public void With_mobs_after_us_a_group_13_m_away_is_not_gone_for()
    {
        // Recorded in the game: half the gatherings walked 5–11 s for 1–3 more mobs, the gathered ones hitting our back.
        var (brain, p) = Ready(max: 9);
        p.PullAreaMetres = 20;
        TargetInfo[] a = [At(10, 10, 100, 0), At(11, 10, 120, 40), At(12, 10, 140, -40)];
        TargetInfo[] far = [At(20, 20, -1300, 0), At(21, 20, -1320, 40), At(22, 20, -1340, -40)];
        Run(brain, 0, 1000, [.. a, .. far]);
        TargetInfo[] aComing = [At(10, 10, 100, 0, attacks: true), At(11, 10, 120, 40, attacks: true), At(12, 10, 140, -40, attacks: true)];
        var next = Run(brain, 1000, 2000, [.. aComing, .. far]);
        Assert.Contains(next, x => x is NoteAction n && n.Text.Contains("3 mob kesiliyor"));
        Assert.DoesNotContain(next, x => x is KeyDownAction d && d.Key == p.Keys.MoveLeft);
    }

    [Fact]
    public void Gathers_the_groups_close_by_even_with_a_mob_already_on_us()
    {
        var (brain, p) = Ready(max: 9);
        // One mob walked into us and hits; a fresh group 5 m to the left, another 12 m to the right.
        TargetInfo[] onUs = [At(1, 1, 60, 0, attacks: true)];
        TargetInfo[] left = [At(20, 20, -500, 0), At(21, 20, -520, 50), At(22, 20, -540, -50)];
        TargetInfo[] farRight = [At(30, 30, 1200, 0), At(31, 30, 1220, 50), At(32, 30, 1240, -50)];
        var actions = Run(brain, 0, 1000, [.. onUs, .. left, .. farRight]);
        Assert.Contains(actions, x => x is NoteAction n && n.Text.Contains("toplanıyor"));
        Assert.Contains(actions, x => x is KeyDownAction d && d.Key == p.Keys.MoveLeft);   // to the close group
        Assert.DoesNotContain(actions, x => x is KeyDownAction d && d.Key == p.Keys.MoveRight);

        // Only far groups: the mob on us is fought, no gathering.
        var (brain2, p2) = Ready(max: 9);
        var fight = Run(brain2, 0, 1000, [.. onUs, .. farRight]);
        Assert.DoesNotContain(fight, x => x is NoteAction n && n.Text.Contains("toplanıyor"));
        Assert.Contains(fight, x => x is KeyDownAction d && d.Key == p2.Keys.Attack);
    }

    [Fact]
    public void Gives_up_a_group_it_cannot_get_to()
    {
        var (brain, _) = Ready(max: 9);
        // A group 5 m away that we never get closer to (behind a wall).
        TargetInfo[] walled = [At(20, 20, -500, 0), At(21, 20, -520, 50), At(22, 20, -540, -50)];
        var actions = Run(brain, 0, 8000, walled);
        Assert.Contains(actions, x => x is NoteAction n && n.Text.Contains("ulaşılamadı"));
        // Then the normal fight takes over (walking to the nearest mob), no gathering note again soon.
        var after = Run(brain, 8000, 12000, walled);
        Assert.DoesNotContain(after, x => x is NoteAction n && n.Text.Contains("ulaşılamadı"));
    }

    [Fact]
    public void Stops_gathering_when_hp_is_low()
    {
        var (brain, _) = Ready(max: 9);
        TargetInfo[] first = [Mob(10, 10, 40, 100), Mob(11, 10, 60, 150)];
        TargetInfo[] coming = [Mob(10, 10, 40, 100, attacks: true), Mob(11, 10, 60, 150, attacks: true)];
        TargetInfo[] fresh = [Mob(20, 20, -500, 1000), Mob(21, 20, -520, 1050)];
        Run(brain, 0, 500, [.. first, .. fresh]);          // gathering starts
        Run(brain, 500, 1000, [.. coming, .. fresh]);      // the first group comes, on to the next
        var low = Run(brain, 1000, 2000, [.. coming, .. fresh], hp: 0.5);
        Assert.Contains(low, x => x is NoteAction n && n.Text.StartsWith("Can azaldı"));
        Assert.Equal(BotPhase.Fighting, brain.Phase);
    }

    [Fact]
    public void Off_means_no_gathering()
    {
        var (brain, p) = Ready();
        p.PullGroups = false;
        TargetInfo[] a = [Mob(10, 10, 40, 100), Mob(11, 10, 60, 150)];
        var actions = Run(brain, 0, 1000, a);
        Assert.DoesNotContain(actions, x => x is NoteAction n && n.Text.Contains("toplanıyor"));
    }
}

public class PullSizeTests
{
    /// <summary>2027-01-01: the number at 3, five to seven on it: the next group was gone for whatever it brought.</summary>
    [Theory]
    [InlineData(3, 2, false)]  // 2 after us + 3 = 5, more than one over
    [InlineData(5, 2, true)]
    [InlineData(5, 3, false)]  // another three lies right beside the group
    [InlineData(12, 3, true)]  // a strong one gathers as before
    public void A_weak_character_leaves_a_group_that_brings_too_many(int most, int after, bool goes)
    {
        TargetInfo Mob(int id, int group, double x, bool attacks = false) => new(id, new Point(960 + (int)(x / 2), 540), Math.Abs(x), 130, 103,
            305, 305, 56, attacks, attacks, group, new Vec3(x, 0, 0));
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = false, PullMaxMobs = most, PullAreaMetres = 15 };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        TargetInfo[] sleeping = [Mob(20, 20, -900), Mob(21, 20, -920), Mob(22, 20, -940)];
        TargetInfo[] beside = after == 3 ? [Mob(30, 30, -1000), Mob(31, 30, -1010), Mob(32, 30, -1020)] : [];
        var walked = new List<BotAction>();
        for (double t = 0; t < 2500; t += 100)
            walked.AddRange(brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), 1920, 1080, 1, 1, 0, 1)
            {
                // The first group wakes after half a second.
                Targets = [.. Enumerable.Range(0, after).Select(i => Mob(10 + i, 10, 100 + 10 * i, t >= 500)), .. sleeping, .. beside],
                Walking = true, AttackPower = 189,
            }));
        Assert.Equal(goes, walked.OfType<KeyDownAction>().Any(k => k.Key == p.Keys.MoveLeft));
    }

    /// <summary>2027-01-02 03:44: six on a character that takes 4, all of two groups it went for itself, woken one by one
    /// within 6 s: only the first one awake was counted as the next group was chosen.</summary>
    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    [InlineData(12, true)]
    public void The_rest_of_a_group_just_hit_is_counted_before_the_next_one_is_gone_for(int most, bool goes)
    {
        TargetInfo Mob(int id, int group, double x, bool attacks = false) => new(id, new Point(960 + (int)(x / 2), 540), Math.Abs(x), 130, 103,
            305, 305, 56, attacks, attacks, group, new Vec3(x, 0, 0));
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = false, PullMaxMobs = most, PullAreaMetres = 15 };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        var walked = new List<BotAction>();
        for (double t = 0; t < 2500; t += 100)
            walked.AddRange(brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), 1920, 1080, 1, 1, 0, 1)
            {
                // The first group: one awake after half a second, the other two still on their way.
                Targets = [Mob(10, 10, 100, t >= 500), Mob(11, 10, 120), Mob(12, 10, 140), Mob(20, 20, -900), Mob(21, 20, -920), Mob(22, 20, -940)],
                Walking = true, AttackPower = 189,
            }));
        Assert.Equal(goes, walked.OfType<KeyDownAction>().Any(k => k.Key == p.Keys.MoveLeft));
    }

    private static GameState Fight(double ms, int attackers, double hp)
    {
        var center = new Point(960, 540);
        var targets = Enumerable.Range(0, attackers)
            .Select(i => new TargetInfo(100 + i, new Point(center.X + 40 + i, center.Y), 90, 130, 365, 400, 585, 56, false, AttacksMe: true)).ToArray();
        return new GameState(TimeSpan.FromMilliseconds(ms), 1920, 1080, hp, 1, 0, 1) { Targets = targets, Walking = true, AttackPower = 189 };
    }

    [Fact]
    public void A_fight_that_went_badly_means_fewer_mobs_next_time_an_easy_one_more()
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PullGroups = true, PullMaxMobs = 9 };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        var notes = new List<string>();
        void Run(double from, double to, int attackers, double hp)
        {
            for (double t = from; t < to; t += 100)
                notes.AddRange(brain.Tick(Fight(t, attackers, hp)).OfType<NoteAction>().Select(n => n.Text));
        }
        Assert.Equal(9, brain.PullCap(p));
        Run(0, 2000, 9, 0.8);
        Run(2000, 3000, 9, 0.3);        // 9 on us, HP down to 30 %
        Run(3000, 3500, 0, 0.5);        // over
        Assert.Equal(7, brain.PullCap(p));
        Assert.Contains(notes, n => n.Contains("en fazla 7 mob"));

        Run(3500, 5000, 7, 0.8);        // an easy fight right after the danger: not raised yet
        Run(5000, 5500, 0, 0.8);
        Assert.Equal(7, brain.PullCap(p));
        Run(200_000, 201_500, 7, 0.8);  // 7 on us, HP stayed high, minutes later
        Run(201_500, 202_000, 0, 0.8);
        Assert.Equal(7, brain.PullCap(p)); // one easy fight isn't enough (2026-12-18)
        Run(202_000, 203_500, 7, 0.8);  // the second one in a row
        Run(203_500, 204_000, 0, 0.8);
        Assert.Equal(8, brain.PullCap(p));
        Assert.Contains(notes, n => n.Contains("İki dövüş üst üste rahat geçti"));
        Run(204_000, 204_500, 2, 0.2);  // a small fight going badly doesn't count (fewer than 3)
        Run(204_500, 205_000, 0, 0.5);
        Assert.Equal(8, brain.PullCap(p));
    }

    [Fact]
    public void A_number_that_went_wrong_at_a_place_is_come_back_to_slowly_and_kept_for_it()
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PullGroups = true, PullMaxMobs = 20 };
        p.PullLearned["c2"] = 9;
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        double t = 0;
        void One(int attackers, double hp, double x = 10_000)
        {
            foreach (int now in new[] { attackers, 0 })
                for (double end = t + 1000; t < end; t += 100)
                    brain.Tick(Fight(t, now, hp) with { MapName = "c2", Home = new Vec3(x, 5000, 0) });
        }
        One(9, 0.3);
        Assert.Equal(7, brain.PullCap(p));
        t += 200_000;
        One(7, 0.8); One(7, 0.8);
        Assert.Equal(8, brain.PullCap(p));
        One(8, 0.8); One(8, 0.8); One(8, 0.8);
        Assert.Equal(8, brain.PullCap(p));                 // nine went wrong here: two easy ones aren't enough
        One(8, 0.8);
        Assert.Equal(9, brain.PullCap(p));
        Assert.Equal(new PullPlace("c2", 100, 50, 9, 10), Assert.Single(p.PullPlaces));

        // Three mobs going wrong say nothing about nine.
        One(3, 0.3);
        Assert.Equal(7, brain.PullCap(p));
        // Another place starts from the map's number and learns its own; back here the old one is known.
        t += 200_000;
        One(7, 0.8, x: 40_000); One(7, 0.8, x: 40_000);
        Assert.Equal(8, brain.PullCap(p));
        One(1, 1, x: 11_000);
        Assert.Equal(7, brain.PullCap(p));
    }

    [Fact]
    public void Running_away_from_a_bad_fight_does_not_make_it_count_as_easy()
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PullGroups = true, PullMaxMobs = 9 };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        void Run(double from, double to, int attackers, double hp)
        {
            for (double t = from; t < to; t += 100)
                brain.Tick(Fight(t, attackers, hp));
        }
        Run(0, 1000, 7, 0.8);
        Run(1000, 1500, 7, 0.25);       // danger: lowered at once
        Assert.Equal(5, brain.PullCap(p));
        Run(1500, 1700, 0, 0.3);        // ran away: none on us for a moment
        Run(1700, 4000, 5, 0.75);       // back, the rest went fine
        Run(4000, 4500, 0, 0.75);
        Assert.Equal(5, brain.PullCap(p));
    }

    [Theory]
    [InlineData(9)]
    [InlineData(0)] // the mobs not seen for that one look (2027-01-02 09:35: away with 5 on us, the number stayed)
    public void Running_away_counts_though_a_potion_works_the_next_moment(int after)
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PullGroups = true, PullMaxMobs = 9 };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        var notes = new List<string>();
        bool Danger() => notes.Any(n => n.StartsWith("Tehlike", StringComparison.Ordinal));
        void Tick(double t, double hp, int on = 9) => notes.AddRange(brain.Tick(Fight(t, on, hp)).OfType<NoteAction>().Select(n => n.Text));
        double t = 0, hp = 1;
        for (; !Danger() && hp > 0.41; t += 100, hp -= 0.022)
            Tick(t, hp);
        Assert.True(Danger());
        Tick(t, 0.65, after); // 2027-01-02 08:44: can %47 with 9 on us, the number stayed at 7
        Assert.Equal(7, brain.PullCap(p));
        Assert.Single(notes, n => n.Contains("bundan sonra en fazla 7"));
        Tick(t + 100, 0.65);
        Assert.Equal(7, brain.PullCap(p));
    }

    [Fact]
    public void A_second_danger_with_mobs_on_us_all_along_lowers_the_number_again()
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PullGroups = true, PullMaxMobs = 12 };
        p.PullLearned["c2"] = 12;
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        void Run(double from, double to, int attackers, double hp)
        {
            for (double t = from; t < to; t += 100)
                brain.Tick(Fight(t, attackers, hp) with { MapName = "c2" });
        }
        Run(0, 1000, 6, 0.8);
        Run(1000, 2000, 6, 0.35);
        Assert.Equal(10, brain.PullCap(p));
        Run(2000, 3000, 8, 0.3);        // the same danger still: once
        Run(3000, 4000, 8, 0.5);        // not healed yet
        Run(4000, 5000, 8, 0.3);
        Assert.Equal(10, brain.PullCap(p));
        Run(5000, 6000, 3, 0.9);        // healed, never without a mob on us (2027-01-01 20:44)
        Run(6000, 7000, 8, 0.27);
        Assert.Equal(6, brain.PullCap(p));
        Run(7000, 8000, 3, 0.9);        // the healing isn't taken for an easy fight
        Run(8000, 9000, 0, 0.9);
        Assert.Equal(6, brain.PullCap(p));
    }
}

public class PullUnreachableTests
{
    private static readonly Point Center = new(960, 540);
    private static TargetInfo At(int id, int group, double x) =>
        new(id, new Point(Center.X + (int)(x / 5), Center.Y), Math.Abs(x), 130, 103, 305, 305, 56, false, false, group, new Vec3(x, 0, 0));

    [Fact]
    public void A_group_that_could_not_be_reached_is_not_tried_again_for_minutes()
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = false, PullMaxMobs = 9, Breaks = false };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        TargetInfo[] wall = [At(10, 10, 800), At(11, 10, 820), At(12, 10, 840)]; // never gets closer
        var notes = new List<string>();
        for (double t = 0; t < 120_000; t += 100)
            notes.AddRange(brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), 1920, 1080, 1, 1, 0, 1)
                { Targets = wall, Walking = true, AttackPower = 189 }).OfType<NoteAction>().Select(n => n.Text));
        Assert.Single(notes, n => n.Contains("Gruba ulaşılamadı"));
    }

    [Fact]
    public void A_group_we_keep_getting_closer_to_is_not_given_up_after_four_seconds()
    {
        // Recorded: 18 of 23 gatherings in an evening gave a group up after a flat 4 s, also ones only a detour away.
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = false, PullMaxMobs = 9, Breaks = false };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        var notes = new List<string>();
        for (double t = 0; t < 8000; t += 100)
        {
            double x = 1400 - t * 0.15;                       // slowly closer: 1.5 m a second (a detour)
            TargetInfo[] group = [At(10, 10, x), At(11, 10, x + 20), At(12, 10, x + 40)];
            notes.AddRange(brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), 1920, 1080, 1, 1, 0, 1)
                { Targets = group, Walking = true, AttackPower = 189 }).OfType<NoteAction>().Select(n => n.Text));
        }
        Assert.DoesNotContain(notes, n => n.Contains("Gruba ulaşılamadı"));
    }

    [Fact]
    public void A_mob_given_up_on_that_is_next_to_us_now_is_hit()
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = false, PullMaxMobs = 9, Breaks = false, PullGroups = false };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        TargetInfo[] far = [At(10, 10, 800)];
        for (double t = 0; t < 20_000; t += 100)          // can't get closer: left as unreachable
            brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), 1920, 1080, 1, 1, 0, 1) { Targets = far, Walking = true, AttackPower = 189 });
        TargetInfo[] close = [At(10, 10, 100)];            // now it stands right by us (still asleep)
        var actions = new List<BotAction>();
        for (double t = 20_000; t < 22_000; t += 100)
            actions.AddRange(brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), 1920, 1080, 1, 1, 0, 1) { Targets = close, Walking = false, AttackPower = 189 }));
        Assert.Contains(actions, a => a is KeyDownAction d && d.Key == p.Keys.Attack);
    }
}

public class PullFinishFirstTests
{
    private static readonly Point Center = new(960, 540);
    private static TargetInfo At(int id, int group, double x, int hp = 600, bool attacks = false) =>
        new(id, new Point(Center.X + (int)(x / 5), Center.Y), Math.Abs(x), 130, 365, hp, 600, 56, false, attacks, group, new Vec3(x, 0, 0));

    [Fact]
    public void No_new_gathering_while_a_hurt_mob_hits_us_right_here()
    {
        // Recorded: gathering started again while a mob at 24 % HP was being hit; the bot walked off and came back.
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = false, PullMaxMobs = 9, Breaks = false };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        TargetInfo[] mobs = [At(1, 1, 90, hp: 150, attacks: true), At(10, 10, 600), At(11, 10, 620), At(12, 10, 640)];
        var actions = new List<BotAction>();
        for (double t = 0; t < 2000; t += 100)
            actions.AddRange(brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), 1920, 1080, 1, 1, 0, 1)
                { Targets = mobs, Walking = false, AttackPower = 189 }));
        Assert.DoesNotContain(actions, a => a is NoteAction n && n.Text.Contains("toplanıyor"));
        Assert.Equal(BotPhase.Fighting, brain.Phase);
    }
    [Fact]
    public void A_group_right_beside_is_gathered_while_a_healthy_mob_hits_us()
    {
        // Seen by the user: a lone mob cut alone with a fine group next to it. The mob hitting us has 70 % HP
        // left and a sleeping group sleeps 6 m away: it is gone for (the mob follows), not left for later.
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = false, PullMaxMobs = 9, Breaks = false };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        TargetInfo[] mobs = [At(1, 1, 90, hp: 420, attacks: true), At(10, 10, 600), At(11, 10, 620), At(12, 10, 640)];
        var actions = new List<BotAction>();
        for (double t = 0; t < 2000; t += 100)
            actions.AddRange(brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), 1920, 1080, 1, 1, 0, 1)
                { Targets = mobs, Walking = false, AttackPower = 189 }));
        Assert.Contains(actions, a => a is NoteAction n && n.Text.Contains("toplanıyor"));
        Assert.Contains(actions, a => a is KeyDownAction d && d.Key == p.Keys.MoveRight);
    }
}

public class ArcherTests
{
    private static readonly Point Center = new(960, 540);
    private static TargetInfo At(int id, int group, double x, int hp = 818, bool attacks = false, bool ranged = false) =>
        new(id, new Point(Center.X + (int)(x / 5), Center.Y), Math.Abs(x), 130, 365, hp, 818, 56, attacks, attacks, group, new Vec3(x, 0, 0), ranged);

    private static List<BotAction> Run(BotProfile p, TargetInfo[] mobs, double ms = 1500)
    {
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        var actions = new List<BotAction>();
        for (double t = 0; t < ms; t += 100)
            actions.AddRange(brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), 1920, 1080, 1, 1, 0, 1)
                { Targets = mobs, Walking = true, AttackPower = 189 }));
        return actions;
    }

    [Fact]
    public void With_nothing_to_hit_here_the_archer_is_walked_to_first()
    {
        // The one fighting up close comes by itself (to the right); the archer stays 3 m off (to the left).
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = false, PullGroups = false, Breaks = false };
        var actions = Run(p, [At(1, 0, 250, attacks: true), At(2, 0, -300, attacks: true, ranged: true)]);
        Assert.Contains(actions, a => a is KeyDownAction d && d.Key == p.Keys.MoveLeft);
        Assert.DoesNotContain(actions, a => a is KeyDownAction d && d.Key == p.Keys.MoveRight);
    }

    [Fact]
    public void Only_archers_left_the_next_group_close_by_is_gathered()
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = false, PullMaxMobs = 9, Breaks = false, PullAreaMetres = 5 };
        // An archer shooting from 3 m, a sleeping group 9 m off (outside the 5 m gathering area).
        var actions = Run(p, [At(1, 1, -300, hp: 400, attacks: true, ranged: true), At(10, 10, 900), At(11, 10, 920), At(12, 10, 940)]);
        Assert.Contains(actions, a => a is NoteAction n && n.Text.Contains("toplanıyor"));
        Assert.Contains(actions, a => a is KeyDownAction d && d.Key == p.Keys.MoveRight);
    }
}

public class PullAreaTests
{
    private const int W = 1920, H = 1080;
    private static readonly Point Center = new(W / 2, H / 2);

    private static TargetInfo At(int id, int group, double x, int exp) =>
        new(id, new Point(Center.X + (int)(x / 5), Center.Y), Math.Abs(x), 130, exp, 305, 305, 56, false, false, group, new Vec3(x, 0, 0));

    [Fact]
    public void Groups_near_the_area_edge_are_not_gathered()
    {
        // A 10 m area: a rich group 9 m to the right (inside the area, but walking there around things
        // would take us over its edge — recorded on c3) and a cheaper one 6 m to the left.
        var p = new BotProfile { LeashMeters = 10, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = false, PullMaxMobs = 9 };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        TargetInfo[] rich = [At(10, 10, 900, 900), At(11, 10, 920, 900), At(12, 10, 940, 900)];
        TargetInfo[] cheap = [At(20, 20, -600, 100), At(21, 20, -620, 100), At(22, 20, -640, 100)];
        var actions = new List<BotAction>();
        for (double t = 0; t < 1500; t += 100)
            actions.AddRange(brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), W, H, 1, 1, 0, 1)
                { Targets = [.. rich, .. cheap], Walking = true, AttackPower = 189, Position = new Vec3(0, 0, 0) }));
        Assert.Contains(actions, x => x is KeyDownAction d && d.Key == p.Keys.MoveLeft);
        Assert.DoesNotContain(actions, x => x is KeyDownAction d && d.Key == p.Keys.MoveRight);
    }
    [Fact]
    public void A_group_is_not_given_up_right_after_something_else_came_between()
    {
        // Recorded: a sell trip (3 minutes) came back and the group being walked to was given up that very
        // second — the time away counted as time spent failing to get there.
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = false, PullMaxMobs = 9, Breaks = false };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        TargetInfo[] group = [At(10, 10, 1000, 300), At(11, 10, 1020, 300), At(12, 10, 1040, 300)];
        GameState State(double ms) => new(TimeSpan.FromMilliseconds(ms), W, H, 1, 1, 0, 1) { Targets = group, Walking = true, AttackPower = 189 };
        for (double t = 0; t < 1000; t += 100)
            brain.Tick(State(t));
        // Three minutes elsewhere, then back: still walking to it, not given up.
        var back = new List<BotAction>();
        for (double t = 181_000; t < 182_000; t += 100)
            back.AddRange(brain.Tick(State(t)));
        Assert.DoesNotContain(back, x => x is NoteAction n && n.Text.Contains("Gruba ulaşılamadı"));
        Assert.Contains(back, x => x is KeyDownAction d && d.Key == p.Keys.MoveRight);
    }
    [Fact]
    public void Gathering_goes_on_with_a_group_next_to_the_character()
    {
        // Seen by the user: groups beside the character left asleep. The first group was 3 m to the right; the
        // next one is 7 m to the left — next to us, though 10 m from the first group: it is gathered too.
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = false, PullMaxMobs = 9, Breaks = false };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        GameState State(double ms, TargetInfo[] mobs) => new(TimeSpan.FromMilliseconds(ms), W, H, 1, 1, 0, 1) { Targets = mobs, Walking = true, AttackPower = 189 };
        TargetInfo[] first = [At(10, 10, 300, 300), At(11, 10, 320, 300), At(12, 10, 340, 300)];
        for (double t = 0; t < 1000; t += 100)
            brain.Tick(State(t, first));
        TargetInfo Coming(int id, double x) => new(id, new Point(Center.X + (int)(x / 5), Center.Y), Math.Abs(x), 130, 300, 305, 305, 56, true, true, 10, new Vec3(x, 0, 0));
        TargetInfo[] next = [Coming(10, 100), Coming(11, 120), Coming(12, 140), At(20, 20, -700, 300), At(21, 20, -720, 300), At(22, 20, -740, 300)];
        var actions = new List<BotAction>();
        for (double t = 1000; t < 2500; t += 100)
            actions.AddRange(brain.Tick(State(t, next)));
        Assert.DoesNotContain(actions, x => x is NoteAction n && n.Text.Contains("başka grup yok"));
        Assert.Contains(actions, x => x is KeyDownAction d && d.Key == p.Keys.MoveLeft);
    }
    [Fact]
    public void The_group_beside_comes_before_a_somewhat_richer_one_far_off()
    {
        // Seen by the user: off to a far group with one right beside. 3 m to the right: 300 EXP mobs; 10 m to the
        // left: 384 EXP ones with twice the HP — the one beside is gathered first.
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = false, PullMaxMobs = 9, Breaks = false };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        TargetInfo Rich(int id, double x) => new(id, new Point(Center.X + (int)(x / 5), Center.Y), Math.Abs(x), 130, 384, 624, 624, 56, false, false, 20, new Vec3(x, 0, 0));
        TargetInfo[] mobs = [At(10, 10, 300, 300), At(11, 10, 320, 300), At(12, 10, 340, 300), Rich(20, -1000), Rich(21, -1020), Rich(22, -1040)];
        var actions = new List<BotAction>();
        for (double t = 0; t < 1000; t += 100)
            actions.AddRange(brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), W, H, 1, 1, 0, 1) { Targets = mobs, Walking = true, AttackPower = 189 }));
        Assert.DoesNotContain(actions, x => x is KeyDownAction d && d.Key == p.Keys.MoveLeft);
    }
    [Theory]
    [InlineData(500, true)]    // 5 m beside us: gathered at 55 % HP
    [InlineData(1200, false)]  // 12 m off: needs the full 70 %
    public void With_less_HP_only_a_group_beside_is_gathered(double x, bool gathered)
    {
        var p = new BotProfile { LeashMeters = 0, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = false, PullMaxMobs = 9, Breaks = false, PullMinHp = 0.7 };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        TargetInfo[] group = [At(10, 10, x, 300), At(11, 10, x + 20, 300), At(12, 10, x + 40, 300)];
        var actions = new List<BotAction>();
        for (double t = 0; t < 1000; t += 100)
            actions.AddRange(brain.Tick(new GameState(TimeSpan.FromMilliseconds(t), W, H, 0.55, 1, 0, 1) { Targets = group, Walking = true, AttackPower = 189 }));
        Assert.Equal(gathered, actions.Any(a => a is NoteAction n && n.Text.Contains("toplanıyor")));
    }
}
