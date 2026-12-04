using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

/// <summary>Which potion is bought at the shop: the size chosen, never the new character's one on the key.</summary>
public class PotionChoiceTests
{
    [Theory]
    [InlineData("Kırmızı İksir(K)", "HP", 0, true)]
    [InlineData("Kırmızı İksir (K)", "HP", 0, true)]
    [InlineData("Kırmızı İksir(O)", "HP", 0, false)]
    [InlineData("Kırmızı İksir(O)", "HP", 1, true)]
    [InlineData("Kırmızı İksir(B)", "HP", 2, true)]
    [InlineData("Mavi İksir(K)", "MP", 0, true)]
    [InlineData("Mavi İksir(K)", "HP", 0, false)]
    [InlineData("Kırmızı iksir (XXL)", "HP", 2, false)]
    [InlineData("Kırmızı iksir (T.)", "HP", 0, false)]
    [InlineData("Gök Mavisi İksir(K)", "MP", 0, false)]
    public void The_chosen_size_of_the_kind_is_bought(string name, string kind, int size, bool bought) =>
        Assert.Equal(bought, BotEngine.PotionToBuy(name, kind, size));

    [Theory]
    [InlineData("Kırmızı iksir (K)", "HP", true)]   // a new character's potion, written otherwise
    [InlineData("Mavi İksir (K)", "MP", true)]
    [InlineData("Mavi iksir (T.)", "MP", false)]    // the tower's
    [InlineData("Mor İksir(O)", "HP", false)]
    public void Every_potion_of_a_kind_counts(string name, string kind, bool counts) =>
        Assert.Equal(counts, BotEngine.PotionOfKind(name, kind));

    [Fact]
    public void The_name_in_the_log() =>
        Assert.Equal("Mavi İksir (K)", BotEngine.PotionToBuyName("MP", 0));
}
