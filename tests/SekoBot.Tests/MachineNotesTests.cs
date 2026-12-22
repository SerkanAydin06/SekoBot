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
