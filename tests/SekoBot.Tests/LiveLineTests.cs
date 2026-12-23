using System.Net;
using System.Net.Sockets;
using MQTTnet;
using MQTTnet.Server;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

[Collection("AllLogs")]
public class LiveLineTests
{
    private static LiveLink Link(string root) => LiveLink.Save(root, "mqtts://Abc.s1.eu.hivemq.cloud:8883/", "bot", "gizli");

    [Fact]
    public void TheSettingsStayAndTheKeyToo()
    {
        string root = Directory.CreateTempSubdirectory("anlik").FullName;
        try
        {
            Assert.False(LiveLink.Read(root).Set);
            var link = Link(root);
            Assert.True(link.Set);
            Assert.Equal("abc.s1.eu.hivemq.cloud", link.Host);
            Assert.Equal(link, LiveLink.Read(root));
            var again = LiveLink.Save(root, "abc.s1.eu.hivemq.cloud", "bot2", "");
            Assert.Equal(("bot2", "gizli", link.Key), (again.User, again.Password, again.Key));
            LiveLink.Off(root);
            Assert.False(LiveLink.Read(root).Set);
            Assert.False(LiveLink.LooksRight("bir şey"));
            Assert.NotNull(Pool.PoolFiles.RuleOf(LiveLink.FileName));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void OnlyTheKeyOpensIt()
    {
        string a = Directory.CreateTempSubdirectory("anlik").FullName, b = Directory.CreateTempSubdirectory("anlik").FullName;
        try
        {
            var mine = Link(a);
            var other = Link(b);
            var closed = mine.Close(new BotNews("Ali", ["merhaba\r\n"], null), "yer");
            Assert.DoesNotContain("Ali", System.Text.Encoding.UTF8.GetString(closed));
            Assert.Equal("merhaba\r\n", mine.Open<BotNews>(closed, "yer")!.Lines[0]);
            Assert.Null(other.Open<BotNews>(closed, "yer"));
            Assert.Null(mine.Open<BotNews>(closed, "başka"));
            closed[^1] ^= 1;
            Assert.Null(mine.Open<BotNews>(closed, "yer"));
            Assert.Null(mine.Open<BotNews>([1, 2], "yer"));
        }
        finally { Directory.Delete(a, true); Directory.Delete(b, true); }
    }

    [Fact]
    public void LinesTheFileHasDontComeTwice()
    {
        string[] lines = ["2026-12-23 [10:00:01] a\r\n", "2026-12-23 [10:00:02] b\r\n", "2026-12-23 [10:00:03] c\r\n"];
        Assert.Equal(lines, LiveLine.Fresh(lines, null));
        Assert.Equal(lines, LiveLine.Fresh(lines, "2026-12-23 [10:00:01] önceki"));
        Assert.Equal(lines[2..], LiveLine.Fresh(lines, "2026-12-23 [10:00:02] b"));
        Assert.Equal(lines[2..], LiveLine.Fresh(lines, "2026-12-23 [10:00:02] başka"));
    }

    [Fact]
    public async Task NewsReachesTheComputerOverAServer()
    {
        string root = Directory.CreateTempSubdirectory("anlik").FullName, folder = Path.Combine(root, "gunluk");
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        using var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint()
            .WithDefaultEndpointBoundIPAddress(IPAddress.Loopback).WithDefaultEndpointPort(port).Build());
        server.ValidatingConnectionAsync += e =>
        {
            if (e.UserName != "bot" || e.Password != "gizli")
                e.ReasonCode = MQTTnet.Protocol.MqttConnectReasonCode.BadUserNameOrPassword;
            return Task.CompletedTask;
        };
        await server.StartAsync();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        MqttClientOptions[] Way(string password) => [new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).WithCredentials("bot", password).Build()];
        var link = Link(root);
        AllLogs.Forget();
        var work = new List<Task>();
        try
        {
            var refused = new LiveLine(link, folder, "X", () => true, () => true, Way("yanlış"));
            var ex = await Assert.ThrowsAnyAsync<Exception>(() => refused.RunAsync(() => { }, stop.Token));
            Assert.Contains("şifre", ex.Message);

            var up = new CountdownEvent(2);
            var machine = new LiveLine(link, folder, "MAKINE", () => false, () => false, Way("gizli"));
            var computer = new LiveLine(link, folder, "EV", () => true, () => true, Way("gizli"));
            work.Add(machine.RunAsync(() => up.Signal(), stop.Token));
            work.Add(computer.RunAsync(() => up.Signal(), stop.Token));
            Assert.True(await Task.Run(() => up.Wait(15_000)));
            AllLogs.Show(new BotCard("Anlikci", 25, "Saldırıyor", Tone.Green, true, 1, 1, 5, 6, 7, 8, 9, 10, 0, "1 sa"));
            AllLogs.Line("2026-12-23 [10:00:01] ilk\r\n");
            string log = Path.Combine(folder, "Anlikci" + AllLogs.LogEnd);
            async Task Until(Func<bool> so)
            {
                while (!so())
                    await Task.Delay(50, stop.Token);
            }
            await Until(() => machine.Took("EV") && AllLogs.LiveNews(false, 1000) == null);
            AllLogs.Line("2026-12-23 [10:00:02] ikinci\r\n");
            await Until(() => AllLogs.LiveNews(false, 1000) == null);
            var text = File.ReadAllText(log);
            Assert.Contains("ilk\r\n", text);
            Assert.EndsWith("ikinci\r\n", text);
            Assert.Equal(1, text.Split("ilk").Length - 1);
            var reader = new BotLogReader(folder, "Anlikci");
            reader.Read();
            Assert.Equal("anlık", reader.Card?.Via);
            Assert.Equal(["EV"], machine.HostsNow().Select(h => h.Machine));
        }
        finally
        {
            stop.Cancel();
            foreach (var w in work)
                await Record.ExceptionAsync(() => w);
            await server.StopAsync();
            AllLogs.Forget();
            Directory.Delete(root, true);
        }
    }
}
