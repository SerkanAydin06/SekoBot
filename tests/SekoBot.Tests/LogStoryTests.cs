using System.Drawing;
using System.Net;
using System.Net.Sockets;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class LogStoryTests
{
    private static LogStory Of(string text) => LogStory.Of(new DateTime(2026, 12, 23, 7, 0, 0), text);

    [Theory]
    [InlineData("💎 Yere düştü: Büyük Balta+1 (2 m, 4.000 yang) — alınacak.", "Special", "Büyük Balta+1")]
    [InlineData("💎 Ölümcül Plaka Zırh+2 hemen yanımızda; dövüş arasında alınıyor.", "Special", "Ölümcül Plaka Zırh+2")]
    [InlineData("🎁 Yere düştü: Fasulyeli Hamur (1 m) — alınıyor.", "Special", "Fasulyeli Hamur")]
    [InlineData("⭐ Çorap: yerine geri dönülüyor (9 m).", "Special", "Çorap")]
    [InlineData("🔍 Efsununa bakmak için alındı: Tahta Kolye+0; istenen efsun yoksa elden çıkarılacak.", "Item", "Tahta Kolye+0")]
    [InlineData("🛒 Ali (Sv 69): 44 ürün, en pahalısı Kristal kase 18,8 milyon yang.", "Market", "Kristal kase")]
    [InlineData("🛒 Ali (Sv 37): 9 ürün, en pahalısı Yılan Kuyruğu+ 999.999 yang.", "Market", "Yılan Kuyruğu+")]
    [InlineData("Bu bölgede başka grup yok; toplanan 7 mob kesiliyor. (en yakın uyuyan grup 11 m)", "Fight", "")]
    [InlineData("Karakter öldü; \"Burada yeniden başla\" bekleniyor.", "Death", "")]
    [InlineData("Bir şeye takıldı; yandan dolanılıyor.", "Way", "")]
    [InlineData("💰 12 eşya Market NPC'sine satıldı; alana dönüldü, avlanmaya devam.", "Sale", "")]
    [InlineData("💬 Fısıltı — Ali: selam", "Message", "")]
    [InlineData("Oyun \"WAIT!\" dedi: F2 becerisi hazır olmadan basılmış.", "Trouble", "")]
    [InlineData("🔬 Z 1×", "Detail", "")]
    [InlineData("☕ Mola bitti; giriş yapılıp kaldığı yerden devam edilecek.", "Break", "")]
    [InlineData("🌐 IP denetimi: başka makine duyulmuyor.", "System", "")]
    public void ALineTellsWhatItIsAbout(string line, string topic, string item)
    {
        var story = Of(line);
        Assert.Equal(topic, story.Topic.ToString());
        Assert.Equal(item, story.Item);
        Assert.True(char.IsLetterOrDigit(story.Title[0]));
    }

    [Fact]
    public void TheMeasuresGoApart()
    {
        var story = Of("🗑 İstenmeyen eşya alındı: Savaş Tırpanı+0 (toplama tuşu: eşyaya yürüyüp; Z anında istenen 39 px; çöp: 39 px, 41 px; 5 mob dibimizde); sakin bir yerde atılacak.");
        Assert.DoesNotContain("px", story.Title);
        Assert.StartsWith("İstenmeyen eşya alındı: Savaş Tırpanı+0", story.Title);
        Assert.Contains("39 px", story.Rest);
        Assert.Equal("Savaş Tırpanı+0", story.Item);
        Assert.NotEmpty(story.Means);
        // Short brackets say something: they stay.
        Assert.Contains("(3 m, 3.000 yang)", Of("💎 Yere düştü: Sahte Kılıç+1 (3 m, 3.000 yang) — alınacak.").Title);
        // The numbers don't make it another thing.
        Assert.Equal(Of("Envanterde 5 boş yer kaldı.").Same, Of("Envanterde 4 boş yer kaldı.").Same);
    }

    [Fact]
    public void AScreenIsAskedForAndComes()
    {
        string folder = Directory.CreateTempSubdirectory("ekran").FullName;
        try
        {
            Assert.False(ScreenAsk.Wanted(folder, "Ali"));
            ScreenAsk.Ask(folder, "Ali");
            Assert.True(ScreenAsk.Wanted(folder, "Ali"));
            Assert.Empty(ScreenAsk.Wishes(folder, folder)); // looked at over the local network: not through the pool
            File.SetLastWriteTimeUtc(Path.Combine(folder, "Ali" + ScreenAsk.AskEnd), DateTime.UtcNow.AddMinutes(-1));
            Assert.False(ScreenAsk.Wanted(folder, "Ali"));

            ScreenAsk.AskPool(folder, "Veli");
            Assert.Equal("Veli", Assert.Single(ScreenAsk.Wishes(folder, folder)).Name);
            using var picture = new Bitmap(1920, 1080);
            byte[] jpeg = ScreenAsk.Jpeg(picture, ScreenAsk.PoolSide);
            Assert.False(ScreenAsk.Save(ScreenAsk.PoolShot(folder, "Veli"), new byte[500])); // not a picture
            Assert.True(ScreenAsk.Save(ScreenAsk.PoolShot(folder, "Veli"), jpeg));
            File.SetLastWriteTimeUtc(ScreenAsk.PoolShot(folder, "Veli"), DateTime.UtcNow.AddSeconds(5));
            Assert.Empty(ScreenAsk.Wishes(folder, folder)); // come: asked no more
            using var read = new Bitmap(ScreenAsk.PoolShot(folder, "Veli"));
            Assert.Equal(new Size(1280, 720), read.Size);
            Assert.Equal(Pool.PoolKind.Whole, Pool.PoolFiles.RuleOf(ScreenAsk.PoolFolder + "/Veli.jpg")?.Kind);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task TheComputerSaysWhenItWantsTheScreen()
    {
        string folder = Directory.CreateTempSubdirectory("ekranag").FullName;
        using var stop = new CancellationTokenSource();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var serving = AllLogsNet.ServeAsync(listener, folder, stop.Token);
        try
        {
            using (var line = new AllLogsNet.Line(IPAddress.Loopback, port, TimeSpan.FromSeconds(20)))
            {
                line.Send(new BotNews("Ali", ["x\r\n"], null, Shows: true));
                Assert.False(line.ScreenWanted);
                ScreenAsk.Ask(folder, "Ali");
                line.Send(new BotNews("Ali", ["x\r\n"], null)); // an older PARDUS isn't asked
                Assert.False(line.ScreenWanted);
                line.Send(new BotNews("Ali", ["x\r\n"], null, Shows: true));
                Assert.True(line.ScreenWanted);
                using var picture = new Bitmap(300, 200);
                line.Send(new BotNews("Ali", [], null, Shows: true, Screen: ScreenAsk.Jpeg(picture, 1600)));
                Assert.True(File.Exists(ScreenAsk.LocalShot(folder, "Ali")));
                ScreenAsk.Stop(folder, "Ali");
                line.Send(new BotNews("Ali", ["x\r\n"], null, Shows: true));
                Assert.False(line.ScreenWanted);
            }
        }
        finally
        {
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => serving);
            Directory.Delete(folder, true);
        }
    }
}
