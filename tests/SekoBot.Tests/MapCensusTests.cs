using SekoBot.Bot;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

public class MapCensusTests
{
    private static TimeSpan Min(double m) => TimeSpan.FromMinutes(m);
    private static string Name(int vnum) => vnum == 101 ? "Kurt" : "";

    [Fact]
    public void Tells_how_far_the_list_can_be_trusted()
    {
        var census = new MapCensus();
        var me = new Vec3(0, 0, 0);
        Assert.Empty(census.Look("c2", me, [new(1, 101, 100, 0, new Vec3(150, 0, 0)), new(2, 101, 9000, 0, null), new(3, 5, 9500, 0, null), new(4, 5, 9900, 0, null)], [], Name, Min(0)));
        Assert.False(census.Due("c2", Min(0.5)));
        Assert.True(census.Due("c1", Min(0.5)));
        Assert.True(census.Due("c2", Min(1)));
        // 2 walked 5 m, 3 stayed, 4 went, 5 came.
        string line = Assert.Single(census.Look("c2", me, [new(1, 101, 100, 0, new Vec3(150, 0, 0)), new(2, 101, 9500, 0, null), new(3, 5, 9500, 0, null), new(5, 5, 1, 0, null)], [], Name, Min(1)));
        Assert.Contains("4 mob (2 tanesinin türü biliniyor)", line);
        Assert.Contains("0" + System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator + "5 m şaşıyor", line);
        Assert.Contains("%50'i dakikada yer değiştirdi; dakikada 1 silindi, 1 eklendi", line);
        // Not again every minute.
        Assert.Empty(census.Look("c2", me, [], [], Name, Min(2)));
    }

    [Fact]
    public void Only_what_can_be_fought_is_taken_from_the_list()
    {
        MobInfo Kind(int vnum, string rank, int damage) => new(vnum, "T" + vnum, 9, 50, 0, 0, 0, 1) { Traits = new(rank, "", "", 0, 0, damage, 200, 0, 0, 0) };
        var kinds = new[] { Kind(101, "0", 30), Kind(591, "5", 100), Kind(8001, "5", 0), Kind(20016, "5", 0) }.ToDictionary(k => k.Vnum);
        var mobs = MapCensus.Fightable([new(1, 101, 10, 20, null), new(2, 591, 0, 0, null), new(3, 8001, 0, 0, null), new(4, 20016, 0, 0, null), new(5, 102, 0, 0, null)], kinds, 400);
        Assert.Equal([(101, false, false, false), (591, true, true, false), (8001, true, false, true)], mobs.Select(m => (m.Vnum, m.Boss, m.HitsHard, m.IsMetin)));
        Assert.Equal((10, 200, 50), ((int)mobs[0].Position.X, mobs[0].MaxHp, mobs[0].Exp));
    }

    [Fact]
    public void The_best_place_of_a_whole_map_is_found_quickly()
    {
        var random = new Random(1);
        var mobs = new List<WorldMob>();
        for (int i = 0; i < 3000; i++)
            mobs.Add(new WorldMob(i, 101, "Kurt", 9, 200, 200, new Vec3(random.Next(-30000, 30000), random.Next(-30000, 30000), 0), Exp: 50));
        for (int i = 0; i < 25; i++)
            mobs.Add(new WorldMob(9000 + i, 102, "Ayı", 9, 200, 200, new Vec3(-20000 + i % 5 * 300, 12000 + i / 5 * 300, 0), Exp: 80));
        var took = System.Diagnostics.Stopwatch.StartNew();
        var spot = FarmSpotFinder.Best(mobs, new Config.BotProfile(), default, "c2", 200, maxDistance: 30000)!;
        Assert.InRange(spot.Position.DistanceXY(new Vec3(-19400, 12600, 0)), 0, 1000);
        Assert.True(took.Elapsed < TimeSpan.FromSeconds(10), $"{took.Elapsed}");
    }

    [Fact]
    public void A_metin_stone_is_told_once()
    {
        var census = new MapCensus();
        MapMob stone = new(20, 8003, 3000, 4000, null);
        Assert.Contains("50 m uzakta", Assert.Single(census.Look("c2", default, [], [stone], Name, Min(0))));
        Assert.DoesNotContain(census.Look("c2", default, [], [stone], Name, Min(1)), l => l.Contains("🪨"));
        census.Look("c2", default, [], [], Name, Min(2));
        Assert.Contains(census.Look("c2", default, [], [stone], Name, Min(3)), l => l.Contains("🪨")); // cut, another came
    }
}
