using System.Text;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class AllLogsTests
{
    private static BotCard Card(string name) => new(name, 20, "Saldırıyor", Tone.Green, true, 0.8, 0.5, 14, 300, 200, 12, 34_000, 500, 1, "10 dk");

    [Fact]
    public void ABotsLinesAndStateReachTheWindow()
    {
        string folder = Directory.CreateTempSubdirectory("gunluk").FullName;
        try
        {
            AllLogs.Forget();
            AllLogs.Line("2026-12-19 [14:00:00] mark-önce\r\n");
            AllLogs.Write(folder, true);
            Assert.Empty(Directory.GetFiles(folder)); // whose it is isn't known yet: kept
            AllLogs.Show(Card("Ali"));
            AllLogs.Write(folder, true);
            Assert.Equal(["Ali"], BotLogReader.Keys(folder, TimeSpan.FromHours(1)));
            var reader = new BotLogReader(folder, "Ali");
            Assert.Contains("2026-12-19 [14:00:00] mark-önce", reader.Read());
            Assert.Equal(14, reader.Card?.BagFree);
            Assert.False(AllLogsForm.IsLate(reader));
            AllLogs.Line("2026-12-19 [14:00:05] 💀 mark-sonra\r\n");
            AllLogs.Write(folder, false);
            Assert.Contains("2026-12-19 [14:00:05] 💀 mark-sonra", reader.Read());
            Assert.DoesNotContain(reader.Read(), l => l.Contains("mark-")); // each line once
            // Another character on the same machine: the old one's column goes, its log stays.
            AllLogs.Show(Card("Veli"));
            AllLogs.Write(folder, true);
            Assert.Equal(["Veli"], BotLogReader.Keys(folder, TimeSpan.FromHours(1)));
            Assert.True(File.Exists(Path.Combine(folder, "Ali" + AllLogs.LogEnd)));
        }
        finally
        {
            AllLogs.Forget();
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void AHalfWrittenLineWaits()
    {
        string folder = Directory.CreateTempSubdirectory("gunluk").FullName;
        try
        {
            string path = Path.Combine(folder, "Can" + AllLogs.LogEnd);
            var bytes = Encoding.UTF8.GetBytes("bir\r\nölüm\r\n");
            var reader = new BotLogReader(folder, "Can");
            File.WriteAllBytes(path, bytes[..6]); // in the middle of the "ö"
            Assert.Equal(["bir"], reader.Read());
            File.WriteAllBytes(path, bytes);
            Assert.Equal(["ölüm"], reader.Read());
            File.WriteAllText(path, "yeni\r\n"); // a new file after the old one filled up
            Assert.Equal(["yeni"], reader.Read());
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void ALogLineIsReadBack()
    {
        var line = AllLogsForm.Parse("2026-12-19 [05:43:13] 💰 Satış: 40 eşya");
        Assert.Equal(new DateTime(2026, 12, 19, 5, 43, 13), line?.At);
        Assert.Equal("💰 Satış: 40 eşya", line?.Text);
        Assert.True(AllLogsForm.Important(line!));
        Assert.False(AllLogsForm.Important(AllLogsForm.Parse("2026-12-19 [05:43:13] Kısa mola (4 sn).")!));
        Assert.NotEqual("dead", AllLogsForm.Parse("2026-12-19 [05:43:13] 💎 Yere düştü: Ölümcül Plaka Zırh+0")!.Kind);
        Assert.NotEqual("warn", AllLogsForm.Parse("2026-12-19 [05:43:13] Gruplar toplanıyor (peşe takılıyor).")!.Kind);
        Assert.Null(AllLogsForm.Parse("Sv 20 · devamı"));
    }
}
