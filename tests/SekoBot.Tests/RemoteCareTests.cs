using System.Security.Cryptography;
using System.Text;
using SekoBot.Native;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

[Collection("AllLogs")]
public class RemoteCareTests : IDisposable
{
    private readonly string _main = Directory.CreateTempSubdirectory("ana").FullName, _there = Directory.CreateTempSubdirectory("makine").FullName;
    private readonly List<string> _log = [];
    public void Dispose() { Directory.Delete(_main, true); Directory.Delete(_there, true); }

    private RemoteCare Machine() => new(_there, "calisma1", () => "Ali", t => { lock (_log) _log.Add(t); });
    private static CareDesk Desk(string root, RemoteCare machine) => new(root, async (order, hear, _) => await machine.TakeAsync(order) is { } said && hear(said), "ev");

    /// <summary>The pool brought the main computer's key.</summary>
    private void Named() => LiveLink.Signed(_there, LiveLink.TurnOn(_there, "ANA"), CareDesk.PublicKey(_main));

    [Fact]
    public async Task OnlyTheMainComputerThePoolNamesIsObeyedAndOnlyOnce()
    {
        var machine = Machine();
        string other = Directory.CreateTempSubdirectory("baska").FullName;
        try
        {
            CareDesk mine = Desk(_main, machine), foreign = Desk(other, machine);
            // Nobody is known yet, then only the one the pool names: being the first to ask isn't enough.
            Assert.Null(await machine.TakeAsync(foreign.Sign(new("0", "calisma1", "liste", "veri"))));
            Named();
            Assert.Null(await machine.TakeAsync(foreign.Sign(new("0", "calisma1", "liste", "veri"))));
            Assert.Equal("", RemoteCare.Read(_there).Key);
            var order = mine.Sign(new("1", "calisma1", "liste", "veri"));
            Assert.True((await machine.TakeAsync(order))?.Ok);
            Assert.Null(await machine.TakeAsync(order)); // played again
            Assert.Null(await machine.TakeAsync(foreign.Sign(new("2", "calisma1", "liste", "veri"))));
            Assert.Contains(_log, l => l.StartsWith("⛔", StringComparison.Ordinal));
            Assert.Null(await machine.TakeAsync(mine.Sign(new("3", "baska", "liste", "veri"))));
            Assert.Null(await machine.TakeAsync(mine.Sign(new("4", "*", "liste", "veri")))); // everybody at once: only who is there
            var changed = mine.Sign(new("5", "calisma1", "liste", "veri"));
            Assert.Null(await machine.TakeAsync(changed with { Body = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(changed.Body).Replace("liste", "durum")) }));
            // The same key after the main computer starts again.
            Assert.True((await machine.TakeAsync(Desk(_main, machine).Sign(new("6", "calisma1", "liste", "veri"))))?.Ok);
            Assert.DoesNotContain("PRIVATE", File.ReadAllText(Path.Combine(_main, CareDesk.KeyFile)));
            RemoteCare.Switch(_there, false);
            Assert.Null(await machine.TakeAsync(mine.Sign(new("7", "calisma1", "liste", "veri"))));
            File.WriteAllText(Path.Combine(_there, RemoteCare.SettingsFile), "bozuk");
            Assert.Null(await machine.TakeAsync(mine.Sign(new("8", "calisma1", "liste", "veri"))));
        }
        finally { Directory.Delete(other, true); }
    }

    [Fact]
    public async Task ARenewedKeyIsTakenOnOnlyAfterTheUserSwitchedTheMachineOffAndOn()
    {
        Named();
        var machine = Machine();
        Assert.True((await machine.TakeAsync(Desk(_main, machine).Sign(new("1", "calisma1", "liste", "veri"))))?.Ok);
        // Another Windows: the key can't be opened, and no new one is made by itself.
        string key = Path.Combine(_main, CareDesk.KeyFile);
        File.WriteAllText(key, "dpapi:AAAA");
        Assert.Throws<CryptographicException>(() => CareDesk.PublicKey(_main));
        CareDesk.Renew(_main);
        Assert.Equal("dpapi:AAAA", File.ReadAllText(key + ".eski"));
        LiveLink.Signed(_there, LiveLink.Read(_there), CareDesk.PublicKey(_main));
        Assert.Null(await machine.TakeAsync(Desk(_main, machine).Sign(new("2", "calisma1", "liste", "veri"))));
        Assert.Contains(_log, l => l.Contains("kapatıp aç", StringComparison.Ordinal));
        RemoteCare.Switch(_there, false);
        RemoteCare.Switch(_there, true);
        Assert.True((await machine.TakeAsync(Desk(_main, machine).Sign(new("3", "calisma1", "liste", "veri"))))?.Ok);
    }

    [Fact]
    public async Task FilesComeAndGoWholeAndNothingIsLost()
    {
        Named();
        var desk = Desk(_main, Machine());
        var bytes = RandomNumberGenerator.GetBytes(RemoteCare.Part * 2 + 77);
        string here = Path.Combine(_main, "gidecek.bin"), back = Path.Combine(_main, "gelen.bin"), there = Path.Combine(_there, "alt", "dosya.bin");
        File.WriteAllBytes(here, bytes);
        async Task<CareDesk.Reply> Do(string what, string path, string text = "", string file = "") => await desk.DoAsync(new("ali", what, path, text, file), back);
        Assert.True((await Do("koy", @"veri\alt\dosya.bin", file: here)).Ok);
        Assert.Equal(bytes, File.ReadAllBytes(there));
        Assert.True((await Do("oku", there)).Ok);
        Assert.Equal(bytes, File.ReadAllBytes(back));
        File.WriteAllText(here, "");
        Assert.True((await Do("koy", there, file: here)).Ok); // an empty one, over the old one
        Assert.Equal(0, new FileInfo(there).Length);
        Assert.Equal(bytes, File.ReadAllBytes(Directory.GetFiles(Path.Combine(_there, RemoteCare.BackupFolder), "dosya.bin", SearchOption.AllDirectories).Single()));
        Assert.Contains("dosya.bin", (await Do("liste", @"veri\alt")).Text);
        Assert.True((await Do("tasi", there, @"veri\alt\yeni.bin")).Ok);
        Assert.True((await Do("sil", @"veri\alt")).Ok);
        Assert.False(Directory.Exists(Path.Combine(_there, "alt")));
        Assert.Single(Directory.GetFiles(Path.Combine(_there, RemoteCare.BackupFolder), "yeni.bin", SearchOption.AllDirectories));
        Assert.False((await Do("sil", @"veri\yok.txt")).Ok);
        Assert.Contains(_log, l => l.Contains("silindi"));
    }

    [Fact]
    public async Task WhatMustStayStays()
    {
        Named();
        var machine = Machine();
        var desk = Desk(_main, machine);
        foreach (string path in new[] { @"C:\", @"C:\Windows", @"C:\Windows\System32\x.dll", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"C:\Users", "veri", _there, @"veri\anlik.json", @"veri\bakim.json", @"veri\alt\..\bakim.json" })
            Assert.NotNull(machine.Kept(machine.Full(path)));
        Assert.Null(machine.Kept(machine.Full(@"veri\gunluk.txt")));
        File.WriteAllText(Path.Combine(_there, "anlik.json"), "gizli");
        Assert.False((await desk.DoAsync(new("ali", "oku", @"veri\anlik.json"), Path.Combine(_main, "x"))).Ok);
        Assert.False((await desk.DoAsync(new("veli", "durum"), Path.Combine(_main, "x"))).Ok);
    }

    [Fact]
    public async Task CommandsSayWhatTheySaidAndEnd()
    {
        var done = RemoteCare.CommandAsync("Write-Output 'çalıştı ğüş'; exit 3", TimeSpan.FromSeconds(40));
        var slow = RemoteCare.CommandAsync("Write-Output 'bir'; Start-Sleep 60", TimeSpan.FromSeconds(6));
        Assert.Equal((3, "çalıştı ğüş\n"), await done);
        var (code, text) = await slow;
        Assert.Equal(-1, code);
        Assert.Contains("durduruldu", text);
    }

    [Fact]
    public async Task OverTheRealLine()
    {
        var link = LiveLink.TurnOn(_main, "EV");
        LiveLink.Signed(_there, LiveLink.TurnOn(_there, "EV"), CareDesk.PublicKey(_main));
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        await using var server = await LiveHost.StartAsync(link);
        var up = new CountdownEvent(2);
        var machine = new LiveLine(link, _there, "MAKINE", () => false, () => false, LiveLine.Ways(link, server.Port)) { Care = Machine() };
        var computer = new LiveLine(link, _main, "EV", () => true, () => true, LiveLine.Ways(link, server.Port)) { DeskRoot = _main };
        Task[] work = [machine.RunAsync(() => up.Signal(), stop.Token), computer.RunAsync(() => up.Signal(), stop.Token)];
        Assert.True(await Task.Run(() => up.Wait(15_000)));
        string asks = Path.Combine(_main, CareDesk.Folder, "istek"), answer = Path.Combine(_main, CareDesk.Folder, "cevap", "soru.json");
        Directory.CreateDirectory(asks);
        await File.WriteAllTextAsync(Path.Combine(asks, "soru.json"), "{\"to\":\"Ali\",\"do\":\"durum\"}", stop.Token);
        while (!File.Exists(answer))
            await Task.Delay(100, stop.Token);
        string said = await File.ReadAllTextAsync(answer, stop.Token);
        Assert.Contains("\"Ok\": true", said);
        Assert.Contains("RAM", said);
        stop.Cancel();
        await Task.WhenAny(Task.WhenAll(work), Task.Delay(5000));
    }
}
