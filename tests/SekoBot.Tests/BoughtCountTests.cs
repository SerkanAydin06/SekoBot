using System.Text;
using SekoBot.Config;
using SekoBot.Pool;
using Xunit;

namespace SekoBot.Tests;

public class BoughtCountTests
{
    private static byte[] List(int bought, int most = 500) =>
        Encoding.UTF8.GetBytes($$"""{"MarketWanted":[{"Name":"Hamur","MaxPrice":70000,"Bonuses":[],"BuyMost":{{most}},"Bought":{{bought}}}]}""");

    private static int Merged(byte[]? b, byte[] l, byte[] r) =>
        (int)System.Text.Json.Nodes.JsonNode.Parse(PoolMerge.MergeSettings(b, l, r)!)!["MarketWanted"]![0]!["Bought"]!;

    [Theory]
    [InlineData(10, 25, 179, 194)] // both bought since
    [InlineData(179, 25, 179, 179)] // an old count
    [InlineData(179, 179, 190, 190)]
    [InlineData(179, 0, 179, 0)] // begun anew
    public void What_both_bought_is_counted_together(int had, int mine, int theirs, int all) =>
        Assert.Equal(all, Merged(List(had), List(mine), List(theirs)));

    [Fact]
    public void Joining_the_higher_count_stays_and_the_list_changed_here_too()
    {
        Assert.Equal(179, Merged(null, List(179), List(25)));
        Assert.Equal(190, Merged(List(179), List(179, most: 300), List(190)));
    }

    [Fact]
    public void An_older_list_coming_in_does_not_forget_what_was_bought()
    {
        var profile = new BotProfile { MarketWanted = [new MarketWant { Name = "Hamur", MaxPrice = 70000, BuyMost = 500, Bought = 179 }] };
        NamedProfiles.Apply(Encoding.UTF8.GetString(List(36)), profile);
        Assert.Equal(179, profile.MarketWanted[0].Bought);
        NamedProfiles.Apply(Encoding.UTF8.GetString(List(0)), profile);
        Assert.Equal(0, profile.MarketWanted[0].Bought);
    }
}
