using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

/// <summary>One item written two ways in the market (2026-11-30: "An item with the same key has already been added. Key: Işınlama Yüzüğü").</summary>
public class MarketNameTests
{
    private static string Shop(int id, string name, long price) =>
        $$"""{"id":{{id}},"owner":"S{{id}}","items":[{"name":"{{name}}","vnum":71084,"count":1,"price":{{price}},"bonuses":""}]}""";

    [Fact]
    public void An_item_written_two_ways_is_one_item_in_the_prices()
    {
        string json = $$"""{"map":"shop","shops":[{{Shop(1, "Işınlama Yüzüğü", 100)}},{{Shop(2, "IŞINLAMA YÜZÜĞÜ", 300)}},{{Shop(3, "Işınlama Yüzüğü", 200)}}]}""";
        var book = MarketBook.FromJson(json)!;
        var stats = book.Stats().ToDictionary(s => s.Name, MarketBook.NameComparer);
        var ring = Assert.Single(stats).Value;
        Assert.Equal(3, ring.Shops);
        Assert.Equal(100, ring.Min);
    }
}
