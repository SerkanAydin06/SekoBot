using System.Net;
using MQTTnet;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

[Collection("AllLogs")]
public class LiveLineTests
{
    private static LiveLink Link(string root) => LiveLink.TurnOn(root, "EV");

    [Fact]
    public void TheSettingsStayAndTheKeyToo()
    {
        string root = Directory.CreateTempSubdirectory("anlik").FullName;
        try
        {
            Assert.False(LiveLink.Read(root).Set);
            var link = Link(root);
            Assert.True(link.Set);
            Assert.True(link.RunsOn("ev"));
            Assert.False(link.Ready);
            Assert.Equal(link, LiveLink.Read(root));
            Assert.True(LiveLink.Moved(root, link, "bir-iki.trycloudflare.com"));
            Assert.True(LiveLink.Read(root).Ready);
            var moved = LiveLink.TurnOn(root, "LAPTOP");
            Assert.Equal((link.User, link.Password, link.Key, "LAPTOP", ""), (moved.User, moved.Password, moved.Key, moved.Server, moved.Host));
            Assert.False(LiveLink.Moved(root, link, "bir-iki.trycloudflare.com")); // the server went elsewhere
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
    public void TheTunnelSaysItsAddress()
    {
        Assert.Equal("one-two-three.trycloudflare.com", LiveTunnel.AddressIn("2026-12-23T18:00:00Z INF |  https://one-two-three.trycloudflare.com   |"));
        Assert.Null(LiveTunnel.AddressIn("Thank you for trying Cloudflare Tunnel. https://developers.cloudflare.com"));
        Assert.Null(LiveTunnel.AddressIn("Post \"https://api.trycloudflare.com/tunnel\": timeout"));
    }

    [Fact]
    public async Task NewsReachesTheComputerOverAServer()
    {
        string root = Directory.CreateTempSubdirectory("anlik").FullName, folder = Path.Combine(root, "gunluk");
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var link = Link(root);
        await using var server = await LiveHost.StartAsync(link);
        // The computer straight, the machine through the door the tunnel comes to.
        MqttClientOptions[] Door(LiveLink l) => [new MqttClientOptionsBuilder().WithWebSocketServer(o => o.WithUri($"ws://127.0.0.1:{server.DoorPort}/{l.Place}/m")).WithCredentials(l.User, l.Password).Build()];
        using var web = new HttpClient();
        Assert.Equal("ok", await web.GetStringAsync($"http://127.0.0.1:{server.DoorPort}/{link.Place}/ok"));
        Assert.Equal(HttpStatusCode.NotFound, (await web.GetAsync($"http://127.0.0.1:{server.DoorPort}/")).StatusCode);
        AllLogs.Forget();
        var work = new List<Task>();
        try
        {
            var refused = new LiveLine(link, folder, "X", () => true, () => true, Door(link with { Password = "yanlış" }));
            var ex = await Assert.ThrowsAnyAsync<Exception>(() => refused.RunAsync(() => { }, stop.Token));
            Assert.Contains("şifre", ex.Message);

            var up = new CountdownEvent(2);
            var machine = new LiveLine(link, folder, "MAKINE", () => false, () => false, Door(link));
            var computer = new LiveLine(link, folder, "EV", () => true, () => true, LiveLine.Ways(link, server.Port));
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

            // A command from the computer: only the bot it names does it, once, and answers.
            var done = new List<string>();
            LiveLine.Obey = async text => { lock (done) done.Add(text); await Task.Yield(); return ("oldu: " + text, text == "ekran" ? new byte[] { 1, 2, 3 } : null); };
            var answer = await computer.AskAsync("anlikci", "dur", TimeSpan.FromSeconds(10));
            Assert.Equal(("oldu: dur", null), (answer?.Text, answer?.Picture));
            Assert.Equal([1, 2, 3], (await computer.AskAsync("Anlikci", "ekran", TimeSpan.FromSeconds(10)))?.Picture);
            Assert.Null(await computer.AskAsync("Baskasi", "dur", TimeSpan.FromSeconds(1)));
            Assert.Equal(["dur", "ekran"], done);
            LiveLine.Obey = null;

            // A shop read by one bot reaches the other one in the market.
            Bot.MarketTogether.Forget();
            Bot.MarketTogether.Said? came = null;
            Bot.MarketTogether.Came = s => came = s;
            Bot.MarketTogether.Read("s|shop", new Bot.MarketBook.Shop { Id = 5, Owner = "Veli", Seen = DateTime.Now, Items = [new() { Name = "İnci", Price = 7 }] });
            await Until(() => came != null);
            Assert.Equal(("s|shop", "Veli", "İnci"), (came!.Market, came.Shops[0].Shop.Owner, came.Shops[0].Shop.Items[0].Name));
            Bot.MarketTogether.Came = null;

            // The screen: only while a window looks.
            int taken = 0, side = 0;
            using var picture = new System.Drawing.Bitmap(400, 300);
            ScreenAsk.Camera = s => { (side, taken) = (s, taken + 1); return ScreenAsk.Jpeg(picture, s); };
            await Task.Delay(1500, stop.Token);
            Assert.Equal(0, taken);
            ScreenAsk.Ask(folder, "Anlikci");
            string shot = ScreenAsk.LocalShot(folder, "Anlikci");
            await Until(() => File.Exists(shot));
            var first = File.GetLastWriteTimeUtc(shot);
            await Until(() => File.GetLastWriteTimeUtc(shot) > first);
            Assert.Equal(ScreenAsk.PoolSide, side);
            ScreenAsk.Stop(folder, "Anlikci");
            await Until(() => ScreenAsk.Looked(folder).Count == 0);
            await Task.Delay(ScreenAsk.Looking + TimeSpan.FromSeconds(2), stop.Token);
            int then = taken;
            await Task.Delay(1500, stop.Token);
            Assert.Equal(then, taken);
        }
        finally
        {
            ScreenAsk.Camera = null;
            LiveLine.Obey = null;
            stop.Cancel();
            foreach (var w in work)
                await Record.ExceptionAsync(() => w);
            AllLogs.Forget();
            Directory.Delete(root, true);
        }
    }
}
