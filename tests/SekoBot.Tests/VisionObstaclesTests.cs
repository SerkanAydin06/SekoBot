using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

/// <summary>GÖRÜNTÜ mode's obstacle book (<see cref="VisionObstacles"/>): catches put on the map, sure when seen again.</summary>
public class VisionObstaclesTests
{
    private static readonly DateTime At = new(2026, 12, 7, 12, 0, 0);

    [Fact]
    public void One_catch_is_not_sure_a_second_near_it_is()
    {
        var spots = new List<VisionObstacles.Spot>();
        VisionObstacles.Add(spots, 1000, 1000, false, At);
        Assert.False(Assert.Single(spots).Sure);
        VisionObstacles.Add(spots, 1200, 1100, false, At.AddMinutes(3));
        var spot = Assert.Single(spots);
        Assert.True(spot.Sure);
        Assert.Equal(2, spot.Hits);
        Assert.Equal(1100, spot.X, 3);
    }

    [Fact]
    public void A_tree_is_sure_at_once_and_a_far_catch_is_another_spot()
    {
        var spots = new List<VisionObstacles.Spot>();
        VisionObstacles.Add(spots, 1000, 1000, true, At);
        Assert.True(Assert.Single(spots).Sure);
        VisionObstacles.Add(spots, 5000, 1000, false, At);
        Assert.Equal(2, spots.Count);
    }

    [Fact]
    public void A_full_list_lets_the_oldest_unsure_one_go()
    {
        var spots = new List<VisionObstacles.Spot>();
        for (int i = 0; i < VisionObstacles.MostPerMap; i++)
            VisionObstacles.Add(spots, i * 1000, 0, i == 0, At.AddSeconds(i));
        VisionObstacles.Add(spots, 0, 50000, false, At.AddDays(1));
        Assert.Equal(VisionObstacles.MostPerMap, spots.Count);
        Assert.Contains(spots, s => s.X == 0 && s.Y == 0); // the tree stays
        Assert.DoesNotContain(spots, s => s.X == 1000 && s.Y == 0); // the oldest unsure one went
    }
}
