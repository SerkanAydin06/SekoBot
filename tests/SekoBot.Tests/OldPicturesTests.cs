using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

public class OldPicturesTests
{
    [Fact]
    public void Only_old_screens_go()
    {
        string data = Path.Combine(Path.GetTempPath(), "sekobot-pics-" + Guid.NewGuid().ToString("N"));
        var now = DateTime.UtcNow;
        string Put(string path, double days)
        {
            string file = Path.Combine(data, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "x");
            File.SetLastWriteTimeUtc(file, now.AddDays(-days));
            return file;
        }
        try
        {
            string old = Put("ekran-uyumsuz/olum.png", 4), deep = Put("konum-ornek/c2/a.png", 9);
            string[] kept =
            [
                Put("ekran-uyumsuz/yeni.png", 2), Put("ekran-uyumsuz/pazar-okunamadi-1-2.png", 30), Put("profile.json", 30),
                Put("gorunum-esya-gorselleri/yay.png", 30), Put("haritalar/c2.yollar.png", 30), Put("sayim/not.txt", 30),
            ];
            Assert.Equal(2, OldPictures.Clean(data, now));
            Assert.False(File.Exists(old));
            Assert.False(File.Exists(deep));
            Assert.All(kept, f => Assert.True(File.Exists(f), f));
        }
        finally { Directory.Delete(data, true); }
    }
}
