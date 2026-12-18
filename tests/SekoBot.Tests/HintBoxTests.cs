using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class HintBoxTests
{
    [Fact]
    public void A_named_sentence_opens_a_point_others_join_it()
    {
        var box = new HintBox("Eşya listesi: her eşya için seçim. Fiyat dükkânın fiyatı. Atma: sakin bir yere geçer (vb. şeyler). Bitti.\nYeni satır burada.");
        Assert.Equal(3, box.Points.Count);
        Assert.StartsWith("Eşya listesi:", box.Points[0]);
        Assert.Contains("Fiyat dükkânın fiyatı.", box.Points[0]);
        Assert.StartsWith("Atma:", box.Points[1]);
        Assert.EndsWith("Bitti.", box.Points[1]);
        Assert.Equal("Yeni satır burada.", box.Points[2]);
    }
}
