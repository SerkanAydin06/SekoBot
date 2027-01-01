using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Memory;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>BELLEK mode: taught routes on the trips, important items gone back for, what doesn't fit the bag left.</summary>
public class MemoryTripTests
{
    private static readonly MapTerrain Open = new("t", [], DateTime.Now);

    private static VisionRoutes.Route Route(params (double X, double Y)[] points) =>
        new() { Name = "Yürünen rota", Points = [.. points.Select(p => new[] { p.X, p.Y })] };

    [Fact]
    public void A_trip_goes_along_the_taught_route_both_ways()
    {
        // Round a corner (the bridge), not straight across.
        var route = Route((0, 0), (20000, 0), (20000, 20000));
        var seller = new Vec3(20300, 20100, 0);
        var farm = new Vec3(300, 500, 0);
        var there = BotEngine.TaughtWay(Open, [route], farm, seller, [], on: false);
        Assert.Contains(there!.Value.Way, c => c.DistanceXY(new Vec3(20000, 0, 0)) < 100);
        Assert.Equal(seller, there.Value.Way[^1]);
        var back = BotEngine.TaughtWay(Open, [route], seller, farm, [], on: false);
        Assert.Contains(back!.Value.Way, c => c.DistanceXY(new Vec3(20000, 0, 0)) < 100);
        Assert.Equal(farm, back.Value.Way[^1]);
    }

    [Fact]
    public void A_farm_area_off_the_route_still_uses_it_and_a_short_walk_or_another_place_does_not()
    {
        var route = Route((0, 0), (20000, 0), (20000, 20000));
        var offIt = new Vec3(-9000, 0, 0);
        Assert.NotNull(BotEngine.TaughtWay(Open, [route], new Vec3(20000, 20000, 0), offIt, [], on: false));
        Assert.Null(BotEngine.TaughtWay(Open, [route], new Vec3(0, 0, 0), new Vec3(2000, 0, 0), [], on: false));      // 20 m
        Assert.Null(BotEngine.TaughtWay(Open, [route], new Vec3(0, 60000, 0), new Vec3(90000, 60000, 0), [], on: false));
        Assert.Null(BotEngine.TaughtWay(Open, [], new Vec3(0, 0, 0), new Vec3(20000, 20000, 0), [], on: false));
    }

    private static WorldSnapshot World(Vec3 me, params GroundItem[] drops) => new(me, null, [], 0, "c2", Drops: drops);

    [Fact]
    public void An_important_item_is_remembered_until_it_is_gone()
    {
        ItemBook.Learn(new ItemInfo(95091, "Define Sandığı", "ITEM_TREASURE_BOX", "", 0));
        var p = new BotProfile { LootRewards = true };
        var card = new GroundItem(5, new Vec3(0, 0, 0), 95091, 1);
        var yang = new GroundItem(6, new Vec3(0, 0, 0), 1, 40);
        var precious = new PreciousDrops();
        precious.See(World(new Vec3(500, 0, 0), card, yang), p, TimeSpan.Zero);
        var away = World(new Vec3(4000, 0, 0));
        precious.See(away, p, TimeSpan.FromSeconds(60));
        Assert.Equal(5, Assert.Single(precious.Far(away, 1500)).Item.Id);
        Assert.Empty(precious.Far(World(new Vec3(9000, 0, 0)), 1500)); // too far now
        // Back there and it isn't in the game's list: gone after a moment.
        var back = World(new Vec3(500, 0, 0));
        precious.See(back, p, TimeSpan.FromSeconds(70));
        Assert.Empty(precious.Far(back, 1500)); // picked up: no going back to the empty place
        precious.See(back, p, TimeSpan.FromSeconds(73));
        Assert.Empty(precious.Far(away, 1500));
        // Ticked "Alma": never.
        p.LootSkip.Add(95091);
        precious.See(World(new Vec3(500, 0, 0), card), p, TimeSpan.FromSeconds(80));
        Assert.Empty(precious.Far(away, 1500));
    }

    [Fact]
    public void An_item_gone_meanwhile_is_forgotten_at_the_edge_of_the_sure_range_too()
    {
        // 2026-12-20: "Çorap; 12,1 m … takıldı": at 12 m it wasn't in the list, the bot turned away, at 12,5 m it was
        // believed in again — back and forth.
        ItemBook.Learn(new ItemInfo(95196, "Kayıp Define Sandığı", "ITEM_TREASURE_BOX", "", 0));
        var p = new BotProfile { LootRewards = true };
        var precious = new PreciousDrops();
        precious.See(World(new Vec3(1400, 0, 0), new GroundItem(5, new Vec3(0, 0, 0), 95196, 1)), p, TimeSpan.Zero);
        double seconds = 10;
        for (int i = 0; i < 10; i++)
        {
            var inside = World(new Vec3(1150, 0, 0));
            precious.See(inside, p, TimeSpan.FromSeconds(seconds += 0.3));
            if (i == 0)
                Assert.Single(precious.Far(inside, 1500)); // walked on towards it, not turned away at the first look
            precious.See(inside, p, TimeSpan.FromSeconds(seconds += 0.3));
            precious.See(World(new Vec3(1250, 0, 0)), p, TimeSpan.FromSeconds(seconds += 0.3));
        }
        Assert.Empty(precious.Far(World(new Vec3(1250, 0, 0)), 1500));
    }

    [Fact]
    public void An_item_that_is_someone_elses_is_not_stood_over()
    {
        ItemBook.Learn(new ItemInfo(95092, "Define Sandığı", "ITEM_TREASURE_BOX", "", 0));
        var p = new BotProfile { LootRewards = true };
        var chest = new GroundItem(5, new Vec3(0, 0, 0), 95092, 1);
        var precious = new PreciousDrops();
        var far = new Vec3(2000, 0, 0);
        precious.See(World(far, chest), p, TimeSpan.Zero);
        Assert.Single(precious.Far(World(far, chest), 1500));
        Assert.Contains("sahibi yazmıyordu", PickProbe.Refused(World(chest.Position, chest with { Whose = DropOwnership.NoOwner })));
        Assert.Null(PickProbe.Refused(World(far, chest)));
        precious.See(World(far, chest with { Takeable = false }), p, TimeSpan.FromSeconds(1));
        Assert.Empty(precious.Far(World(far, chest with { Takeable = false }), 1500));
        precious.See(World(far, chest with { Takeable = true }), p, TimeSpan.FromSeconds(30)); // free now
        Assert.Single(precious.Far(World(far, chest with { Takeable = true }), 1500));
    }

    [Fact]
    public void An_important_item_lost_is_told_with_the_reason()
    {
        ItemBook.Learn(new ItemInfo(95092, "Define Sandığı", "ITEM_TREASURE_BOX", "", 0));
        var p = new BotProfile { LootRewards = true };
        var chest = new GroundItem(5, new Vec3(0, 0, 0), 95092, 1);
        foreach (bool others in new[] { true, false })
        {
            var precious = new PreciousDrops();
            var near = new Vec3(1000, 0, 0);
            precious.See(World(near, chest), p, TimeSpan.Zero, why: "saldıran mob vardı");
            if (others)
                precious.See(World(near, chest with { Takeable = false }), p, TimeSpan.FromSeconds(1));
            for (int s = 2; s < 8; s++)
                precious.See(World(near), p, TimeSpan.FromSeconds(s));
            Assert.Contains(others ? "başkasınındı" : "saldıran mob vardı", Assert.Single(precious.TakeNotes()));
        }
    }

    [Fact]
    public void An_item_the_key_does_not_take_is_stepped_onto()
    {
        var (brain, _) = Started();
        var chest = new GroundSpot(9, new Point(1000, 560), Special: true, At: new Vec3(60, 5, 0), Name: "Sandık");
        double pressed = -1, stepped = -1;
        int taps = 0, after = 0;
        var notes = new List<string>();
        double t = 0;
        for (; t < 5000; t += 100)
            foreach (var a in brain.Tick(State(t) with { Drops = [chest] }))
            {
                if (a is KeyTapAction k && k.Key == Keys.Z) { taps++; if (pressed < 0) pressed = t; if (stepped >= 0) after++; }
                if (a is KeyDownAction d && d.Key is Keys.D or Keys.S or Keys.Right or Keys.Down && pressed >= 0 && stepped < 0) stepped = t;
            }
        Assert.True(pressed >= 0);
        Assert.InRange(stepped, pressed + 400, pressed + 1200);
        Assert.True(after > 2); // and the key goes on being pressed
        notes.AddRange(brain.Tick(State(t)).OfType<NoteAction>().Select(n => n.Text));
        Assert.Contains(notes, n => n.Contains("Sandık") && n.Contains("sn'de alındı"));
    }

    [Fact]
    public void Coming_back_to_an_item_after_a_fight_counts_as_getting_closer()
    {
        // 2026-12-20 06:29: an axe 1 m away, left for a fight, gone back to from 15 m: "ulaşılamadı" at 3.6 m, walking well.
        var (brain, _) = Started();
        var notes = new List<string>();
        void Run(double from, double to, Func<double, double> x, bool item)
        {
            for (double t = from; t < to; t += 100)
            {
                var me = new Vec3(x(t), 0, 0);
                var state = State(t) with { Position = me };
                if (item)
                    state = state with { Drops = [new GroundSpot(9, new Point(960 + (int)((100 - me.X) * 0.7), 540), Special: false, At: new Vec3(100, 0, 0), Name: "Büyük Balta+0", Valuable: true)] };
                notes.AddRange(brain.Tick(state).OfType<NoteAction>().Select(n => n.Text));
            }
        }
        Run(0, 500, _ => 0, item: true);
        Run(500, 30_000, _ => -1000, item: false);
        Run(30_000, 37_500, t => -1000 + (t - 30_000) * 0.12, item: true);
        Assert.DoesNotContain(notes, n => n.Contains("ulaşılamadı") || n.Contains("takıldı"));
    }

    [Fact]
    public void A_special_item_not_reached_is_tried_more_often_than_an_ordinary_one()
    {
        int Fails(bool special)
        {
            var (brain, _) = Started();
            int fails = 0;
            for (double t = 0; t < 240_000; t += 200)
                fails += brain.Tick(State(t) with { Drops = [new GroundSpot(9, new Point(1900, 540), Special: special, At: new Vec3(1200, 0, 0), Name: "Hamur")] })
                    .OfType<NoteAction>().Count(n => n.Text.Contains("Yerdeki eşyaya"));
            return fails;
        }
        Assert.Equal(Brain.SpecialDropTries, Fails(true));
        Assert.Equal(1, Fails(false));
    }

    [Fact]
    public void With_junk_close_by_the_key_is_not_pressed_twice_in_a_row()
    {
        int Presses(double? junkMetres)
        {
            var (brain, _) = Started();
            int taps = 0;
            for (double t = 0; t < 800; t += 100)
                taps += brain.Tick(State(t) with { Drops = [new GroundSpot(9, new Point(980, 545), At: new Vec3(20, 5, 0), Name: "Yang")], JunkNearMetres = junkMetres })
                    .OfType<KeyTapAction>().Count(k => k.Key == Keys.Z);
            return taps;
        }
        Assert.Equal(1, Presses(2));
        Assert.True(Presses(null) >= 2);
    }

    [Theory]
    [InlineData(true, "Baskasi", "Ben", true, false)]  // marked ours, but another's name on it: refused by the game
    [InlineData(true, "Baskasi", "Ben", false, true)]  // our name not seen on any item yet: the mark decides
    [InlineData(true, "Ben", "Ben", false, true)]
    [InlineData(false, "Ben", "Ben", true, true)]
    [InlineData(true, "null", "Ben", true, true)]      // ours and free by now
    [InlineData(false, "null", "Ben", true, false)]    // free for everyone
    [InlineData(true, "Baskasi", "", true, true)]      // our own name not read
    [InlineData(true, null, "Ben", true, true)]
    public void Whose_an_item_is_is_told_by_the_owners_name(bool marked, string? owner, string me, bool seen, bool ours) =>
        Assert.Equal(ours, GameWorldReader.IsOurs(marked, owner, me, seen));

    [Theory]
    [InlineData("bot musun sen", true)]
    [InlineData("BOTSUN", true)]
    [InlineData("b0t", true)]
    [InlineData("şu botçular yine burada", true)]
    [InlineData("makro basıyor", true)]
    [InlineData("hile mi bu", true)]
    [InlineData("selam nasılsın", false)]
    [InlineData("botanik bahçesi", false)]
    [InlineData("robot gibi", false)]
    public void Someone_calling_us_a_bot_is_noticed(string message, bool bot) =>
        Assert.Equal(bot, SocialWatch.SaysBot(message));

    [Theory]
    [InlineData("video kaydi acik", true)]
    [InlineData("VIDEO ALIYORUM", true)]
    [InlineData("KAYIT alıyorum", true)]
    [InlineData("kaydediyorum seni", true)]
    [InlineData("sayfayı kaydır", false)]
    [InlineData("40 tane alırım", false)]
    public void Someone_recording_is_noticed(string message, bool video) =>
        Assert.Equal(video, SocialWatch.SaysVideo(message));

    [Fact]
    public void A_black_listed_player_in_sight_is_found()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Biri" };
        SekoBot.Memory.OtherPlayer Player(string name) => new(name, false, default);
        Assert.Equal("biri", BlackList.SeenOf([Player("Başkası"), Player("biri")], names)?.Name);
        Assert.Null(BlackList.SeenOf([Player("Başkası"), Player("")], names));
        Assert.Null(BlackList.SeenOf(null, names));
        Assert.Equal(SekoBot.Pool.PoolKind.Json, SekoBot.Pool.PoolFiles.RuleOf(BlackList.FileName)?.Kind);
    }

    [Fact]
    public void A_shout_is_not_the_chat_around_us()
    {
        Assert.False(SocialWatch.NearbyChat(new SekoBot.Memory.ChatLine(-5, "Biri", 30, "bot satılık")));
        Assert.True(SocialWatch.NearbyChat(new SekoBot.Memory.ChatLine(1234, "Biri", 30, "botsun")));
    }

    [Fact]
    public void Two_player_kills_within_15_minutes_send_us_to_town()
    {
        var kills = new List<DateTime>();
        var t = new DateTime(2026, 12, 21, 4, 0, 0);
        Assert.False(BotEngine.SecondKill(kills, t));
        Assert.False(BotEngine.SecondKill(kills, t.AddMinutes(20)));
        Assert.True(BotEngine.SecondKill(kills, t.AddMinutes(30)));
        Assert.False(BotEngine.SecondKill(kills, t.AddMinutes(31))); // forgotten once acted on
    }

    [Fact]
    public void Of_two_of_ours_only_the_later_name_moves()
    {
        Assert.True(BotEngine.ShouldYield("Beta", "Alfa"));
        Assert.False(BotEngine.ShouldYield("Alfa", "Beta"));
    }

    [Fact]
    public void Counts_kept_before_an_update_are_gone_on_with()
    {
        var stats = new SessionStats();
        stats.Reset(TimeSpan.FromMinutes(100));
        stats.Restore(kills: 40, exp: 900_000, levels: 1, yang: 5000, hpPotions: 12, mpPotions: 3, took: TimeSpan.FromMinutes(90));
        var report = stats.Report(null, TimeSpan.FromMinutes(100));
        Assert.Equal((40, 900_000L, 1, 5000L, 12, 3), (report.Kills, report.Exp, report.LevelsGained, report.Yang, report.HpPotionsUsed, report.MpPotionsUsed));
        var now = new DateTime(2026, 12, 21, 7, 0, 0);
        Assert.True(BotEngine.GoesOn(now.AddMinutes(-3), now));
        Assert.False(BotEngine.GoesOn(now.AddMinutes(-30), now));
        Assert.True(BotEngine.GoesOn(now.AddMinutes(-30), now, TimeSpan.FromMinutes(15))); // a break in between
        // A break goes on after an update; over or senseless: not.
        Assert.Equal(now.AddMinutes(13), UI.MainForm.StillResting(now.AddMinutes(13), now));
        Assert.Null(UI.MainForm.StillResting(now.AddMinutes(-1), now));
        Assert.Null(UI.MainForm.StillResting(now.AddHours(20), now));
        Assert.Null(UI.MainForm.StillResting(null, now));
    }

    [Fact]
    public void Back_home_close_by_and_no_nearer_the_walk_ends()
    {
        Assert.True(BotEngine.HomeCloseEnough(3000, TimeSpan.FromSeconds(21)));
        Assert.False(BotEngine.HomeCloseEnough(3000, TimeSpan.FromSeconds(10)));
        Assert.False(BotEngine.HomeCloseEnough(9000, TimeSpan.FromSeconds(60)));
    }

    [Fact]
    public void Right_on_the_seller_a_step_aside_before_the_second_click()
    {
        Assert.False(BotEngine.StepsRound(0, 70));
        Assert.True(BotEngine.StepsRound(1, 70));
        Assert.False(BotEngine.StepsRound(1, 220));
        Assert.True(BotEngine.StepsRound(3, 220));
    }

    [Fact]
    public void The_first_step_from_the_seller_goes_back_where_the_character_came_from()
    {
        var seller = new Vec3(1000, 1000, 50);
        var me = new Vec3(1000, 930, 50); // 0,7 m off, on its south side
        var first = BotEngine.StepPoint(seller, me, 1);
        Assert.Equal(1000, first.X, 3);
        Assert.Equal(780, first.Y, 3);
        var points = new[] { 1, 2, 3, 6 }.Select(t => BotEngine.StepPoint(seller, me, t)).ToList();
        Assert.All(points, p => Assert.Equal(220, p.DistanceXY(seller), 3));
        Assert.All(points.Skip(1), p => Assert.True(p.DistanceXY(first) > 150)); // another place each time
    }

    [Fact]
    public void Attacked_by_several_close_to_home_the_walk_ends()
    {
        Assert.True(BotEngine.HomeFoughtFor(3000, 3, 1));
        Assert.False(BotEngine.HomeFoughtFor(3000, 2, 0.9));
        Assert.False(BotEngine.HomeFoughtFor(9000, 8, 0.4));
        Assert.True(BotEngine.HomeFoughtFor(5500, 1, 0.7));
        Assert.False(BotEngine.HomeFoughtFor(5500, 0, 0.7));
        Assert.False(BotEngine.HomeFoughtFor(3000, 1, null));
    }

    [Fact]
    public void Only_a_mob_coming_into_the_way_makes_it_found_again()
    {
        var me = new Vec3(0, 0, 0);
        List<Vec3> way = [new(3000, 0, 0)];
        static WorldMob M(double x, double y) => new(1, 101, "Ayı", 5, 100, 100, new Vec3(x, y, 0));
        Assert.False(BotEngine.MobIntoTheWay([M(1500, 600), M(1000, -560)], me, way));   // gone round, 5,5–6 m off
        Assert.True(BotEngine.MobIntoTheWay([M(1500, 200)], me, way));                   // stepped onto the way
        Assert.False(BotEngine.MobIntoTheWay([M(1500, 200) with { Hp = 0 }], me, way));
    }

    [Fact]
    public void Items_thrown_away_are_known_by_their_id_and_not_picked_again()
    {
        var p = new BotProfile();
        var piles = new List<BotEngine.ThrownPile> { new(new Vec3(0, 0, 0), [11240], TimeSpan.FromSeconds(100)) };
        var thrown = new GroundItem(5, new Vec3(80, 0, 0), 11240, 1, true);
        var other = new GroundItem(6, new Vec3(80, 0, 0), 3030, 1, true);
        var marked = BotEngine.MarkThrown(World(new Vec3(0, 0, 0), thrown, other), piles, TimeSpan.FromSeconds(102));
        Assert.True(marked.Drops![0].Thrown);
        Assert.False(marked.Drops[1].Thrown);
        // Two minutes on, the pile no longer kept away from: the thrown one is still junk, a new one of its kind isn't.
        var fresh = new GroundItem(7, new Vec3(60, 0, 0), 11240, 1, true);
        var later = BotEngine.MarkThrown(World(new Vec3(0, 0, 0), thrown, fresh), piles, TimeSpan.FromSeconds(220));
        Assert.True(BotEngine.Dumped(later.Drops![0], p, null));
        Assert.False(BotEngine.Dumped(later.Drops[1], p, null));
        // Gone from memory after ten minutes.
        BotEngine.MarkThrown(World(new Vec3(0, 0, 0), thrown), piles, TimeSpan.FromSeconds(100) + BotEngine.ThrownKnownFor + TimeSpan.FromSeconds(1));
        Assert.Empty(piles);
    }

    [Fact]
    public void A_refusal_beside_an_item_marked_ours_with_another_name_makes_names_decide()
    {
        var foreign = new GroundItem(5, new Vec3(50, 0, 0), 11240, 1, true, "Baskasi", true, true) { Whose = DropOwnership.Ours };
        var mine = new GroundItem(6, new Vec3(50, 0, 0), 11240, 1, true, "Ben", true, true) { Whose = DropOwnership.Ours };
        var far = new GroundItem(7, new Vec3(900, 0, 0), 11240, 1, true, "Baskasi", true, true) { Whose = DropOwnership.Ours };
        Assert.True(PickProbe.OthersNamed(World(new Vec3(0, 0, 0), foreign), "Ben"));
        Assert.False(PickProbe.OthersNamed(World(new Vec3(0, 0, 0), mine), "Ben"));
        Assert.False(PickProbe.OthersNamed(World(new Vec3(0, 0, 0), far), "Ben"));
        Assert.False(PickProbe.OthersNamed(World(new Vec3(0, 0, 0), foreign), ""));
    }

    [Fact]
    public void A_weapon_worth_its_price_is_remembered_and_told_when_lost()
    {
        ItemBook.Learn(new ItemInfo(95080, "Büyük Kazma+0", "ITEM_WEAPON", "WEAPON_TWO_HANDED", 20000, 40, "ANTI_SURA"));
        ItemBook.Learn(new ItemInfo(95081, "Küçük Kazma+0", "ITEM_WEAPON", "WEAPON_TWO_HANDED", 5000, 40, "ANTI_SURA"));
        var p = new BotProfile { LootEquipment = false, LootEquipmentMinGold = 3000, LootOwnClass = false };
        var axe = new GroundItem(5, new Vec3(0, 0, 0), 95080, 1);
        var cheap = new GroundItem(6, new Vec3(0, 0, 0), 95081, 1);
        var precious = new PreciousDrops();
        precious.See(World(new Vec3(3000, 0, 0), axe), p, TimeSpan.Zero);
        Assert.Empty(precious.TakeNotes()); // 30 m off: not ours to run after
        var near = World(new Vec3(1000, 0, 0), axe, cheap);
        precious.See(near, p, TimeSpan.FromSeconds(1), why: "saldıran mob vardı");
        Assert.Contains("Yere düştü: Büyük Kazma+0 (10 m", Assert.Single(precious.TakeNotes()));
        Assert.True(Assert.Single(precious.Far(near, 1500)).Valuable);
        Assert.Empty(precious.Far(near, 1500, _ => true)); // given with the near ones already
        // Back under a new number: the same item, nothing lost.
        var again = World(new Vec3(1000, 0, 0), axe with { Id = 15 });
        precious.See(again, p, TimeSpan.FromSeconds(20), why: "saldıran mob vardı");
        Assert.Equal(15, Assert.Single(precious.Far(again, 1500)).Item.Id);
        Assert.Empty(precious.TakeNotes());
        // Gone with us 10 m off: told, with why it wasn't gone for.
        for (int s = 21; s < 25; s++)
            precious.See(World(new Vec3(1000, 0, 0)), p, TimeSpan.FromSeconds(s));
        Assert.Matches(@"Alınamadı: Büyük Kazma\+0 — artık yerde yok \(sahibi okunamadı; son görüldüğünde \d+ m; son sebep: saldıran mob vardı\)", Assert.Single(precious.TakeNotes()));
        // Picked up: nothing to tell.
        var other = axe with { Id = 25, Position = new Vec3(5000, 0, 0) };
        precious.See(World(new Vec3(5050, 0, 0), other), p, TimeSpan.FromSeconds(30));
        precious.TakeNotes();
        for (int s = 31; s < 35; s++)
            precious.See(World(new Vec3(5050, 0, 0)), p, TimeSpan.FromSeconds(s));
        Assert.Empty(precious.TakeNotes());
        Assert.Empty(precious.Far(World(new Vec3(5050, 0, 0)), 1500));
    }

    [Fact]
    public void A_number_used_again_for_another_item_isnt_left_because_of_the_old_one()
    {
        var (brain, _) = Started();
        var old = new GroundSpot(9, new Point(1300, 540), At: new Vec3(300, 0, 0), Name: "Yang");
        double t = 0;
        bool Goes(GroundSpot drop, double forMs)
        {
            bool went = false;
            for (double end = t + forMs; t < end; t += 100)
                {
                brain.Tick(State(t) with { Drops = [drop] });
                went |= brain.Phase == BotPhase.Looting;
            }
            return went;
        }
        Goes(old, 60000); // never got closer: left
        Assert.False(Goes(old, 1000));
        var sock = new GroundSpot(9, new Point(1300, 540), Special: true, At: new Vec3(300, 0, 0), Name: "Çorap");
        Assert.True(Goes(sock, 1000));
    }

    [Fact]
    public void A_shop_that_cant_be_got_to_isnt_walked_to_for_ever()
    {
        var nearest = new Dictionary<int, double>();
        Assert.True(BotEngine.GotNearer(nearest, 7, 3000, 1500));
        Assert.True(BotEngine.GotNearer(nearest, 7, 1500, 700));
        Assert.False(BotEngine.GotNearer(nearest, 7, 700, 690)); // held up 7 m away
        Assert.False(BotEngine.GotNearer(nearest, 7, 900, 700)); // back and forth
        Assert.True(BotEngine.GotNearer(nearest, 8, 700, 480)); // another shop
    }

    [Fact]
    public void A_market_scan_that_reads_nothing_says_what_it_did()
    {
        var quiet = new BotEngine.MarketQuiet();
        var t = new DateTime(2026, 12, 23, 2, 35, 0);
        Assert.Null(quiet.Told(5, t));
        quiet.Did("uzaktaki dükkâna yüründü");
        quiet.Did("uzaktaki dükkâna yüründü");
        Assert.Null(quiet.Told(5, t.AddSeconds(40)));
        Assert.Contains("uzaktaki dükkâna yüründü (2 kez)", quiet.Told(5, t.AddSeconds(50)));
        Assert.Null(quiet.Told(5, t.AddSeconds(60)));
        Assert.NotNull(quiet.Told(5, t.AddSeconds(175)));
        Assert.Null(quiet.Told(6, t.AddSeconds(180)));
        Assert.Null(quiet.Told(6, t.AddSeconds(200)));
    }

    [Fact]
    public void A_valuable_weapon_is_taken_with_the_junk_on_it_but_only_after_the_fight()
    {
        TargetInfo attacker = new(30, new Point(1000, 540), 90, 130, 365, 400, 585, 56, false, AttacksMe: true);
        int Taps(bool valuable)
        {
            var (brain, _) = Started();
            var axe = new GroundSpot(9, new Point(965, 545), At: new Vec3(5, 5, 0), Name: "Balta", Valuable: valuable);
            int taps = 0;
            for (double t = 0; t < 2000; t += 100)
                taps += brain.Tick(State(t) with { Drops = [axe], Junk = [axe.Spot] }).Count(a => a is KeyTapAction k && k.Key == Keys.Z);
            return taps;
        }
        Assert.True(Taps(true) > 0);
        Assert.Equal(0, Taps(false));

        bool Walks(bool attacked)
        {
            var (brain, _) = Started();
            var all = new List<BotAction>();
            for (double t = 0; t < 2000; t += 100)
                all.AddRange(brain.Tick(State(t) with
                {
                    Targets = attacked ? [attacker] : [], Attackers = attacked ? [attacker.Spot] : [], MobCandidates = attacked ? [attacker.Spot] : [],
                    FarDrops = [new GroundSpot(9, new Point(2900, 540), At: new Vec3(1200, 0, 0), Far: true, Name: "Balta", Valuable: true)],
                }));
            Assert.Equal(attacked ? "saldıran mob vardı" : "", brain.FarWait);
            return all.Any(a => a is NoteAction n && n.Text.Contains("Balta: yerine geri dönülüyor"));
        }
        Assert.True(Walks(false));
        Assert.False(Walks(true));
    }

    [Fact]
    public void A_valuable_weapon_right_by_us_is_taken_in_the_fight_a_farther_one_after_it()
    {
        TargetInfo attacker = new(30, new Point(1000, 540), 90, 130, 365, 400, 585, 56, false, AttacksMe: true);
        bool Grabs(double units)
        {
            var (brain, _) = Started();
            var all = new List<BotAction>();
            var axe = new GroundSpot(9, new Point(960 + (int)(units / 10), 545), At: new Vec3(units, 0, 0), Name: "Balta", Valuable: true);
            for (double t = 0; t < 2000; t += 100)
                all.AddRange(brain.Tick(State(t) with
                {
                    Targets = [attacker], Attackers = [attacker.Spot], MobCandidates = [attacker.Spot], Drops = [axe],
                }));
            return all.Any(a => a is NoteAction n && n.Text.Contains("dövüş arasında alınıyor"));
        }
        Assert.True(Grabs(200));   // 2 m
        Assert.False(Grabs(600));  // 6 m: after the fight, as before
    }

    private static (Brain Brain, BotProfile P) Started()
    {
        var p = new BotProfile { LeashMeters = 15, SkillEverySec = new int[5], AutoSkills = false, PickUpDrops = true, PullGroups = false };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        return (brain, p);
    }

    private static GameState State(double ms) => new(TimeSpan.FromMilliseconds(ms), 1920, 1080, 1, 1, 0, 1)
    {
        Position = new Vec3(0, 0, 0), Camera = new CameraView(new Vec3(0, 0, 1200), -82, -90, 0, 60), Walking = true, AttackPower = 189, FreeSlots = 3,
    };

    [Fact]
    public void The_bot_goes_back_for_an_item_left_behind_once_nothing_attacks()
    {
        TargetInfo attacker = new(30, new Point(1000, 540), 90, 130, 365, 400, 585, 56, false, AttacksMe: true);
        List<BotAction> Run(bool attacked, double metres)
        {
            var (brain, _) = Started();
            var all = new List<BotAction>();
            for (double t = 0; t < 3000; t += 100)
                all.AddRange(brain.Tick(State(t) with
                {
                    Targets = attacked ? [attacker] : [], Attackers = attacked ? [attacker.Spot] : [], MobCandidates = attacked ? [attacker.Spot] : [],
                    FarDrops = [new GroundSpot(9, new Point(2900, 540), true, new Vec3(metres * 100, 0, 0), Far: true, Name: "Define Sandığı")],
                }));
            return all;
        }
        var back = Run(attacked: false, 30);
        Assert.Contains(back, a => a is NoteAction n && n.Text.Contains("Define Sandığı: yerine geri dönülüyor (30 m)"));
        Assert.Contains(back, a => a is KeyDownAction d && d.Key == Keys.D);
        Assert.DoesNotContain(Run(attacked: true, 30), a => a is NoteAction n && n.Text.Contains("geri dönülüyor"));
        Assert.DoesNotContain(Run(attacked: false, 50), a => a is NoteAction n && n.Text.Contains("geri dönülüyor")); // too far outside the area
    }

    [Fact]
    public void An_item_that_does_not_fit_is_left_until_the_bag_has_more_room()
    {
        var (brain, _) = Started();
        var axe = new GroundSpot(9, new Point(965, 545), At: new Vec3(5, 5, 0));
        int Taps(double from, double to, int free)
        {
            int taps = 0;
            for (double t = from; t < to; t += 100)
                taps += brain.Tick(State(t) with { Drops = [axe], FreeSlots = free }).Count(a => a is KeyTapAction k && k.Key == Keys.Z);
            return taps;
        }
        Assert.True(Taps(0, 2000, 3) > 0);
        brain.GameSaid(0, 0, 1);
        Assert.Equal(0, Taps(2000, 6000, 3));
        Assert.True(Taps(6000, 8000, 8) > 0);
    }

    [Fact]
    public void The_game_saying_there_is_no_room_is_heard()
    {
        var watch = new SocialWatch();
        var p = new BotProfile();
        SocialSnapshot Social(params ChatLine[] chat) => new("Ben", [], [], [], chat, [], 0, 0, "");
        watch.Update(Social(), p, 28, DateTime.Now);
        watch.Update(Social(new ChatLine(-1, "", 0, "Envanterde yeterli boşluk yok."), new ChatLine(12, "Mert", 30, "Envanterde yeterli boşluk yok.")), p, 28, DateTime.Now);
        Assert.Equal(1, watch.NoRooms);
        // The other way the game says it (2027-01-01: a book pressed for 47 times).
        watch.Update(Social(new ChatLine(-1, "", 0, "Envanterin dolu. Eşyayı koyacak yer yok.")), p, 28, DateTime.Now);
        Assert.Equal(1, watch.NoRooms);
    }

    [Fact]
    public void Potions_are_drunk_while_a_trip_walks()
    {
        var (brain, p) = Started();
        var actions = new List<BotAction>();
        for (double t = 0; t < 2000; t += 100)
            actions.AddRange(brain.PotionTick(State(t) with { Hp = 0.2 }));
        Assert.Contains(actions, a => a is KeyTapAction k && k.Key == p.Keys.HpPotion);
        Assert.All(actions, a => Assert.IsType<KeyTapAction>(a));
    }
}
