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
    [InlineData("🔤 Yerdeki adlar (son 10 dk): 455 ad tanındı (90 tanesi atılacağı için alınmadı), 220 yazı okunamadı ya da eşya değildi.", false)]
    [InlineData("👁 Eşyalar arasında gidip geliyordu (hiçbiri alınamadı); yakındakiler bir süre bırakıldı.", false)]
    [InlineData("👁 Dip dibe eşyalar arasındaki eşya tıklandığı hâlde alınamadı; bir süre bırakıldı.", false)]
    [InlineData("👁 Moba 15 sn'de varılamadı; başkasına geçiliyor.", false)]
    [InlineData("💰 Satıcının dükkânı açılmadı; birazdan yeniden deneniyor (1. deneme).", false)]
    [InlineData("👁 Takıldı: moba yürüyemiyor (ekranda zemin kaymıyor); geri çekilip başka yöne dönülüyor.", false)]
    [InlineData("Gruba ulaşılamadı; bırakıldı. (1 m kalmıştı, 12 sn yüründü, peşte 0 mob)", false)]
    [InlineData("🗺 Harita: 2 kez engelin (duvar, kaya, ağaç) etrafından dolanıldı; 0 mob ya da yerdeki eşyaya kısa yol olmadığı için gidilmedi.", false)]
    [InlineData("Giriş denendi (1. kez); sunucu açılmadıysa 3 dakika sonra yeniden.", false)]
    [InlineData("Yerdeki eşyaya (yang; 2,7 m) ulaşılamadı; biraz sonra bir kez daha denenecek.", false)]
    [InlineData("⬆ Puan dağıtma yarıda kaldı (saldırı geldi); 30 saniye sonra yeniden denenecek.", false)]
    [InlineData("⬆ Puan dağıtma yarıda kaldı (beceri penceresi açılamadı); 10 dakika sonra yeniden denenecek.", true)]
    public void Only_what_was_not_done_is_a_failure(string line, bool failure)
    {
        Assert.Equal(failure, FailureList.IsFailure(line));
    }

    [Fact]
    public void A_kept_line_no_more_a_failure_is_dropped_on_opening()
    {
        string path = Path.Combine(Path.GetTempPath(), $"hatalar-{Guid.NewGuid():N}.json");
        try
        {
            var t = new DateTime(2026, 12, 12, 13, 0, 0);
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new[]
            {
                new FailureList.Entry(t, t, "Yerdeki adlar (son 10 dk): 455 ad tanındı, 220 yazı okunamadı ya da eşya değildi.", 1),
                new FailureList.Entry(t, t, "Satıcı ekranda bulunamadı (yeşil \"Satıcı\" yazısı); satış yapılamadı.", 1),
            }));
            var left = new FailureList(path).Items();
            Assert.Single(left);
            Assert.StartsWith("Satıcı", left[0].Text);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("⬆ Puan dağıtma yarıda kaldı (Saldırı (STR) artısına tıklandı ama puan verilmedi); bot yeniden başlatılana kadar denenmeyecek.", "⬆ Puan verildi: Saldırı (STR) +1.")]
    [InlineData("Oyun penceresi öne getirilemedi; tıklama yapılmadı (arkadan tıklanırsa yanlış yere basabilir).", "⬆ Puan verildi: Saldırı (STR) +1.")]
    [InlineData("💰 Market dükkanı açılmadı (1/8): satıcı 0,7 m.", "💰 Market dükkanı açıldı; eşyalar sağ tık + Enter ile satılıyor.")]
    [InlineData("PARDUS 0.4.2700 sürümüne güncellendi ama iş başlatılamadı: Oyun simge durumunda; önce oyunu geri aç.", "🟢 PARDUS 0.4.2755 sürümüne güncellendi; kaldığı yerden devam ediliyor (farm).")]
    public void A_failure_put_right_later_leaves_the_list_and_the_others_stay(string failed, string done)
    {
        var t = new DateTime(2027, 1, 2, 10, 46, 0);
        var list = new FailureList(null);
        Assert.True(list.Add(t, "📡 Telegram komutları okunamadı (502)."));
        Assert.True(list.Add(t, failed));
        Assert.False(list.Add(t.AddMinutes(1), done));
        Assert.StartsWith("Telegram", Assert.Single(list.Items()).Text);
        Assert.True(list.Add(t.AddMinutes(2), failed)); // failed again: told again
        Assert.Equal(2, list.Items().Count);
    }

    [Fact]
    public void Failures_that_differ_only_in_their_numbers_are_one()
    {
        string path = Path.Combine(Path.GetTempPath(), $"hatalar-{Guid.NewGuid():N}.json");
        try
        {
            var t = new DateTime(2027, 1, 2, 9, 0, 0);
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new[]
            {
                new FailureList.Entry(t, t, "Market dükkanı açılmadı (1/8): satıcı 0,7 m.", 2),
                new FailureList.Entry(t.AddHours(1), t.AddHours(1), "Market dükkanı açılmadı (2/8): satıcı 1 m.", 1),
            }));
            var list = new FailureList(path);
            list.Add(t.AddHours(2), "💰 Market dükkanı açılmadı (3/8): satıcı 12,5 m.");
            list.Add(t.AddHours(2), "💎 Alınamadı: Barbar Kılıcı+8 — artık yerde yok.");
            list.Add(t.AddHours(3), "💎 Alınamadı: Barbar Kılıcı+9 — artık yerde yok.");
            var items = list.Items();
            Assert.Equal(3, items.Count);
            Assert.Equal(new FailureList.Entry(t, t.AddHours(2), "Market dükkanı açılmadı (3/8): satıcı 12,5 m.", 4), items[2]);
        }
        finally { File.Delete(path); }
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
