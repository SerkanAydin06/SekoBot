using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class FailureListTests
{
    [Theory]
    [InlineData("💰 Abanoz Küpe+0 satılamadı (yerinde duruyor).", true)]
    [InlineData("🎒 Envanter açılmadı (I tuşu); çantaya bakılamadı.", true)]
    [InlineData("💰 Satıcı ekranda bulunamadı (yeşil \"Satıcı\" yazısı); satış yapılamadı.", true)]
    [InlineData("🗑 Eşya atma iki kez olmadı; bu çalışmada artık atılmayacak.", true)]
    [InlineData("🧪 Çantada hiç Can (HP) iksiri kalmadı.", true)]
    [InlineData("🧭 Farm alanına dönülemedi (yol yok); yol şimdiki yerden yeniden bulunuyor (2. deneme).", true)]
    // Not failures: what the bot meant, the game's own messages, things that happen in a fight.
    [InlineData("💰 Satıldı: Kobra Hançeri+0 (120 yang; vergiden sonra eline 90 yang).", false)]
    [InlineData("🎒 YeşimTaşı atılmadı: adı okununca YeşimTaşı: silah / zırh / malzeme değil, satılacak.", false)]
    [InlineData("💬 Oyun mesajı: Kazanmadığın için bu nesneyi toplayamazsın.", false)]
    [InlineData("👁 Eşya yanında olunduğu hâlde alınamadı (başkasının olabilir ya da çanta dolu); bir süre bırakıldı.", false)]
    [InlineData("🎒 Çantaya bakma yarıda bırakıldı (karakter vuruldu); sonra yeniden bakılacak.", false)]
    [InlineData("👁 Takıldı: moba yürüyemiyor (ekranda zemin kaymıyor); geri çekilip başka yöne dönülüyor.", false)]
    public void Only_what_was_not_done_is_a_failure(string line, bool failure)
    {
        Assert.Equal(failure, FailureList.IsFailure(line));
    }

    [Fact]
    public void The_same_failure_is_counted_newest_first_kept_over_a_restart_and_cleared()
    {
        string path = Path.Combine(Path.GetTempPath(), $"hatalar-{Guid.NewGuid():N}.json");
        try
        {
            var list = new FailureList(path);
            var t = new DateTime(2026, 12, 7, 15, 0, 0);
            Assert.True(list.Add(t, "💰 Abanoz Küpe+0 satılamadı (yerinde duruyor)."));
            Assert.True(list.Add(t.AddMinutes(1), "🎒 Envanter açılmadı (I tuşu); çantaya bakılamadı."));
            Assert.True(list.Add(t.AddMinutes(2), "💰 Abanoz Küpe+0 satılamadı (yerinde duruyor)."));
            Assert.False(list.Add(t.AddMinutes(3), "💰 Satıldı: Kaki Çiçeği (30 yang)."));
            var again = new FailureList(path).Items();
            Assert.Equal(2, again.Count);
            Assert.Equal("Abanoz Küpe+0 satılamadı (yerinde duruyor).", again[0].Text);
            Assert.Equal(2, again[0].Count);
            Assert.Equal(t.AddMinutes(2), again[0].Last);
            list.Clear();
            Assert.Empty(new FailureList(path).Items());
        }
        finally
        {
            File.Delete(path);
        }
    }
}
