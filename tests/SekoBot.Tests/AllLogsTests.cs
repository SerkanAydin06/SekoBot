using System.Net;
using System.Net.Sockets;
using System.Text;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

[Collection("AllLogs")]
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
            AllLogs.Send(n => AllLogs.Save(folder, n), true);
            Assert.Empty(Directory.GetFiles(folder)); // whose it is isn't known yet: kept
            AllLogs.Show(Card("Ali"));
            AllLogs.Send(n => AllLogs.Save(folder, n), true);
            Assert.Equal(["Ali"], BotLogReader.Keys(folder, TimeSpan.FromHours(1)));
            var reader = new BotLogReader(folder, "Ali");
            Assert.Contains("2026-12-19 [14:00:00] mark-önce", reader.Read());
            Assert.Equal(14, reader.Card?.BagFree);
            Assert.False(AllLogsForm.IsLate(reader));
            AllLogs.Line("2026-12-19 [14:00:05] 💀 mark-sonra\r\n");
            AllLogs.Send(n => AllLogs.Save(folder, n), false);
            Assert.Contains("2026-12-19 [14:00:05] 💀 mark-sonra", reader.Read());
            Assert.DoesNotContain(reader.Read(), l => l.Contains("mark-")); // each line once
            // Another character on the same machine: the old one's column goes, its log stays.
            AllLogs.Show(Card("Veli"));
            AllLogs.Send(n => AllLogs.Save(folder, n), true);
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
    public async Task AMachinesNewsGoOverTheNetwork()
    {
        string folder = Directory.CreateTempSubdirectory("gunluk").FullName;
        using var stop = new CancellationTokenSource();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var serving = AllLogsNet.ServeAsync(listener, folder, stop.Token);
        try
        {
            using (var line = new AllLogsNet.Line(IPAddress.Loopback, port))
            using (var other = new AllLogsNet.Line(IPAddress.Loopback, port))
            {
                line.Send(new BotNews("Ali", ["2026-12-19 [14:00:00] bir ölüm\r\n"], Card("Ali")));
                other.Send(new BotNews("Veli", ["2026-12-19 [14:00:00] öbürü\r\n"], Card("Veli")));
                line.Send(new BotNews("Ali", ["2026-12-19 [14:00:01] iki\r\n"], null));
                // A name can't lead out of the folder.
                other.Send(new BotNews(@"..\kaçak", ["x\r\n"], null, "Veli"));
                // Too much at once: the line is closed, nothing written.
                Assert.ThrowsAny<IOException>(() => other.Send(new BotNews("Can", [new string('x', AllLogsNet.MostBytes)], null)));
            }
            Assert.Equal(["2026-12-19 [14:00:00] bir ölüm", "2026-12-19 [14:00:01] iki"], new BotLogReader(folder, "Ali").Read());
            Assert.Equal(["Ali"], BotLogReader.Keys(folder, TimeSpan.FromHours(1)));
            Assert.False(File.Exists(Path.Combine(folder, "Can" + AllLogs.LogEnd)));
            Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(folder)!, "kaçak" + AllLogs.LogEnd)));
        }
        finally
        {
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => serving);
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void AComputerNotAnsweringLeavesNoErrorBehind()
    {
        int left = 0;
        void Count(object? _, UnobservedTaskExceptionEventArgs e)
        {
            if (e.Exception.ToString().Contains("ConnectAsync"))
                Interlocked.Increment(ref left);
        }
        TaskScheduler.UnobservedTaskException += Count;
        try
        {
            // Kept for documentation: nobody is there.
            for (int i = 0; i < 3; i++)
                Assert.Throws<IOException>(() => new AllLogsNet.Line(IPAddress.Parse("192.0.2.1"), 47811, TimeSpan.FromMilliseconds(150)));
            Thread.Sleep(200);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Assert.Equal(0, left);
        }
        finally { TaskScheduler.UnobservedTaskException -= Count; }
    }

    [Fact]
    public void ALineNotTakenIsSentAgain()
    {
        AllLogs.Forget();
        try
        {
            AllLogs.Show(Card("Ali"));
            AllLogs.Line("mark-tekrar");
            Assert.Throws<IOException>(() => AllLogs.Send(_ => throw new IOException(), true));
            var got = new List<string>();
            AllLogs.Send(n => got.AddRange(n.Lines), true);
            Assert.Contains("mark-tekrar", got);
        }
        finally { AllLogs.Forget(); }
    }

    [Theory]
    [InlineData("192.168.198.2", "192.168.198.1")]
    [InlineData("192.168.1.1", null)] // a home router
    [InlineData("8.8.8.2", null)]
    public void TheComputerIsFoundOnlyOnVmwaresNetwork(string gateway, string? computer) =>
        Assert.Equal(computer, AllLogsNet.Computer(IPAddress.Parse(gateway))?.ToString());

    [Fact]
    public void ThePermissionIsOnlyForThisProgramAndThatNetwork()
    {
        string rule = AllLogsNet.RuleArguments(@"C:\PARDUS\PARDUS.exe", IPAddress.Parse("192.168.198.1"));
        Assert.Contains("program=\"C:\\PARDUS\\PARDUS.exe\"", rule);
        Assert.Contains("localip=192.168.198.1 remoteip=192.168.198.0/24", rule);
        Assert.Contains($"protocol=TCP localport={AllLogsNet.Port}", rule);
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
        Assert.True(AllLogsForm.Story("2026-12-19 [05:43:13] 💰 Satış: 40 eşya")!.Important);
        Assert.False(AllLogsForm.Story("2026-12-19 [05:43:13] Kısa mola (4 sn).")!.Important);
        Assert.NotEqual("dead", AllLogsForm.Parse("2026-12-19 [05:43:13] 💎 Yere düştü: Ölümcül Plaka Zırh+0")!.Kind);
        Assert.NotEqual("warn", AllLogsForm.Parse("2026-12-19 [05:43:13] Gruplar toplanıyor (peşe takılıyor).")!.Kind);
        Assert.Null(AllLogsForm.Parse("Sv 20 · devamı"));
    }
}
