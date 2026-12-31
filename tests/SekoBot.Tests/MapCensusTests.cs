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
