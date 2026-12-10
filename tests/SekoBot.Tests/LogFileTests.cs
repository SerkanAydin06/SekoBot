using Xunit;
using SekoBot.UI;

namespace SekoBot.Tests;

public class LogFileTests
{
    [Fact]
    public void The_log_is_turned_even_when_the_old_one_is_held_open()
    {
        string dir = Path.Combine(Path.GetTempPath(), "logfile-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string log = Path.Combine(dir, "gunluk.txt"), old = Path.Combine(dir, "gunluk-eski.txt");
            File.WriteAllText(log, "yeni");
            File.WriteAllText(old, "eski");
            using (new FileStream(old, FileMode.Open, FileAccess.Read, FileShare.Read))
                LogFile.Turn(log, old);
            Assert.False(File.Exists(log));
            Assert.Equal("eski", File.ReadAllText(old));
            Assert.Equal("yeni", File.ReadAllText(Path.Combine(dir, "gunluk-eski-2.txt")));

            File.WriteAllText(log, "daha yeni");
            LogFile.Turn(log, old);
            Assert.Equal("daha yeni", File.ReadAllText(old));
        }
        finally { Directory.Delete(dir, true); }
    }
}
