using System.Text.Json;
using SekoBot.Native;
using SekoBot.Pool;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class MachineNotesTests
{
    private static IpPeers.Note Note(string key, string ip = "1.2.3.4", bool inGame = true) =>
        new(IpPeers.Hello, key, "M", ip, "Char", inGame, DateTime.UtcNow);

    [Fact]
    public void NotesArePooled() =>
        Assert.Equal(PoolKind.Whole, PoolFiles.RuleOf(MachineNotes.Folder + "/" + MachineNotes.FileName("KLON#1"))?.Kind);

    [Fact]
    public void OnlyNewLinesAreTaken()
    {
        Assert.Equal(["c\n"], MachineNotes.New(["a\n", "b\n", "c\n"], "b\n"));
        Assert.Empty(MachineNotes.New(["a\n", "b\n"], "b\n"));
        Assert.Equal(2, MachineNotes.New(["x\n", "y\n"], "b\n").Length);
    }

    [Fact]
    public void ALastLineNotAmongThemIsLookedUpByItsTime()
    {
        string[] lines = ["2026-12-22 [23:59:58] a\r\n", "2026-12-23 [00:00:01] b\r\n", "2026-12-23 [00:00:05] c\r\n"];
        Assert.Equal(lines[2..], MachineNotes.New(lines, "2026-12-23 [00:00:02] 🔬 Z"));
        Assert.Empty(MachineNotes.New(lines, "2026-12-23 [00:00:09] x"));
        Assert.Equal(lines[1..], MachineNotes.New(lines, "2026-12-22 [23:59:58] a"));
    }

    [Fact]
    public void TheSameNoteTwiceAddsNothing()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string[] lines = ["2026-12-23 [00:00:01] b\r\n", "2026-12-23 [00:00:05] c\r\n"];
            for (int i = 0; i < 2; i++)
                AllLogs.Save(folder, new BotNews("Bot", MachineNotes.New(lines, AllLogs.LastSaved(folder, "Bot")), null));
            Assert.Equal(2, File.ReadAllLines(Path.Combine(folder, "Bot.gunluk.txt")).Length);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void TheCenterAloneShowsWhatCameThroughThePool()
    {
        string root = Directory.CreateTempSubdirectory().FullName, folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var card = new BotCard("Ali", 20, "", Tone.Neutral, true, 1, 1, 1, 1, 1, 0, 0, 0, 0, "");
            Directory.CreateDirectory(MachineNotes.Dir(root));
            File.WriteAllText(Path.Combine(MachineNotes.Dir(root), MachineNotes.FileName("KLON#1")),
                JsonSerializer.Serialize(new MachineNotes.Paper(Note("KLON#1"), DateTime.UtcNow, card, ["2026-12-25 [19:00:01] b\r\n"])));
            MachineNotes.ForCenter(root, folder, DateTime.Now);
            Assert.Single(File.ReadAllLines(Path.Combine(folder, "Ali.gunluk.txt")));
        }
        finally { Directory.Delete(root, true); Directory.Delete(folder, true); }
    }

    [Fact]
    public void ARunWithNoDeathIsNotRed()
    {
        Assert.NotEqual(Tone.Red, MainForm.LogLine.Of(DateTime.Now, "Oturum: 97 dk · 1.327 mob · 0 ölüm").Tone);
        Assert.Equal(Tone.Red, MainForm.LogLine.Of(DateTime.Now, "Oturum: 97 dk · 1.327 mob · 10 ölüm").Tone);
    }

    [Fact]
    public void HeardOnTheNetworkGoesFirst()
    {
        var heard = new List<IpPeers.Peer> { new(Note("A"), DateTime.Now) };
        var papers = new[] { new MachineNotes.Paper(Note("A"), DateTime.UtcNow), new MachineNotes.Paper(Note("B"), DateTime.UtcNow) };
        var peers = MachineNotes.AsPeers(papers, heard, DateTime.Now);
        Assert.Equal("B", Assert.Single(peers).Said.Key);
        Assert.NotNull(IpPeers.InWith(heard.Concat(peers), "1.2.3.4"));
    }

    [Fact]
    public void OthersReadFromTheFolder()
    {
        string root = Path.Combine(Path.GetTempPath(), "mn-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(MachineNotes.Dir(root));
            foreach (var key in new[] { "ME", "OTHER", MachineNotes.HostKey + "-LAPTOP" })
                File.WriteAllText(Path.Combine(MachineNotes.Dir(root), MachineNotes.FileName(key)),
                    JsonSerializer.Serialize(new MachineNotes.Paper(Note(key), DateTime.UtcNow, Far: key != "ME" && key != "OTHER")));
            Assert.Equal("OTHER", Assert.Single(MachineNotes.Others(root, "ME")).Said.Key);
            Assert.True(Assert.Single(MachineNotes.Hosts(root)).Far);
        }
        finally { Directory.Delete(root, true); }
    }
}
