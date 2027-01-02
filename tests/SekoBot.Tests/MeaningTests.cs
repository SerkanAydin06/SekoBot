using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class MeaningTests
{
    [Theory]
    [InlineData("ali farma başla", "basla Ali farm")]
    [InlineData("Ali'yi pazara gönder", "basla Ali pazar")]
    [InlineData("cant pazar", "basla CanTest pazar")]
    [InlineData("farma başla", "basla {0} farm")]
    [InlineData("hepsini durdur", "sor dur hepsi")]
    [InlineData("aliyi durdur", "dur Ali")]
    [InlineData("bütün botları balığa başlat", "basla hepsi balik")]
    [InlineData("ekranları göster", "ekran hepsi")]
    [InlineData("ali ekran", "ekran Ali")]
    [InlineData("ali kanal değiştirsin", "sor kanal Ali")]
    [InlineData("alinin oyununu yeniden aç", "sor restart Ali")]
    [InlineData("ali ne yapıyor", "durum Ali")]
    [InlineData("botlar ne yapıyor?", "botlar")]
    [InlineData("makineleri kapat", "sor makinekapat hepsi")]
    [InlineData("klon 1 aç", "makineac Klon-1")]
    [InlineData("makineler", "makineler")]
    [InlineData("09:00 makineleri kapat", "plan 09:00 makine kapat hepsi")]
    [InlineData("her gün 01:30 ali farma başlasın", "plan 01:30 her gün farm Ali")]
    [InlineData("dolunay +8 ara", "ara dolunay +8")]
    [InlineData("dolunay kılıcı+8", "ara dolunay kılıcı+8")]
    [InlineData("kutsama kağıdı kaç para", "fiyat kutsama kağıdı")]
    [InlineData("Fasulyeli Hamur fiyatı", "fiyat Fasulyeli Hamur")]
    [InlineData("dünkü rapor", "rapor dün")]
    [InlineData("haftalık kazanç", "rapor hafta")]
    [InlineData("toplam rapor", "rapor toplam")]
    [InlineData("günlük rapor", "rapor bugün")]
    [InlineData("fırsatlar", "firsat")]
    [InlineData("servetim ne kadar oldu", "servet")]
    [InlineData("izle inci 5m", "izle inci 5m")]
    [InlineData("/durum ali", "durum ali")]
    [InlineData("alisveris kesesi", "ara alisveris kesesi")]
    public void A_sentence_becomes_a_command(string text, string command) =>
        Assert.Equal(command, Meaning.Of(text, ["Ali", "CanTest"], ["Klon-1", "Klon-2"]));

    [Fact]
    public void Little_pictures_are_read_as_words() =>
        Assert.Equal("can %90 · 5 mob · ölüm 2 · çanta 14 boş · süre 1 sa", HomePage.Worded("❤ %90 · ⚔ 5 mob · 💀 2 · 🎒 14 boş · ⏱ 1 sa"));

    [Fact]
    public void A_button_is_done_as_it_is() => Assert.Equal("dur hepsi", Meaning.Of("dur hepsi", ["Ali"], [], exact: true));
}
