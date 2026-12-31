using System.Net;
using SekoBot.Native;
using Xunit;

namespace SekoBot.Tests;

public class IpPeersTests
{
    private static IpPeers.Note Note(string key, string ip, bool inGame, int minute) =>
        new(IpPeers.Hello, key, "M", ip, "C", inGame, new DateTime(2026, 12, 21, 12, minute, 0, DateTimeKind.Utc));

    private static IpPeers.Peer Heard(IpPeers.Note n) => new(n, DateTime.Now);

    [Fact]
    public void Another_machine_in_with_the_same_address_is_found()
    {
        var others = new[] { Heard(Note("A#1", "1.2.3.4", false, 0)), Heard(Note("B#1", "1.2.3.4", true, 5)), Heard(Note("C#1", "5.6.7.8", true, 1)) };
        Assert.Equal("B#1", IpPeers.InWith(others, "1.2.3.4")?.Key);
        Assert.Null(IpPeers.InWith(others, "9.9.9.9"));
        Assert.Null(IpPeers.InWith(others, "")); // the address not known: nothing stopped
    }

    [Fact]
    public void The_one_in_later_goes()
    {
        var early = Note("A#1", "1.2.3.4", true, 1);
        var late = Note("B#1", "1.2.3.4", true, 7);
        Assert.True(IpPeers.Yields(late, early));
        Assert.False(IpPeers.Yields(early, late));
        // In at the same moment: one of them only (the later key).
        var same = Note("C#1", "1.2.3.4", true, 1);
        Assert.True(IpPeers.Yields(same, early) != IpPeers.Yields(early, same));
    }

    [Fact]
    public void The_same_address_is_forbidden_unless_the_user_allows_it()
    {
        Assert.True(new SekoBot.Config.BotProfile().ForbidSameIp);
        // A profile saved before the setting keeps the rule it had.
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<SekoBot.Config.BotProfile>("{}")!.ForbidSameIp);
        var others = new[] { Heard(Note("B#1", "1.2.3.4", true, 5)) };
        Assert.Equal("B#1", IpPeers.Blocks(true, others, "1.2.3.4")?.Key);
        Assert.Null(IpPeers.Blocks(false, others, "1.2.3.4"));
    }

    [Fact]
    public void A_game_closed_for_a_clash_returns_when_the_address_is_free_or_allowed()
    {
        var now = new DateTime(2027, 1, 1, 12, 0, 0);
        var steady = TimeSpan.FromMinutes(3);
        Assert.False(IpPeers.MayReturn(true, DateTime.MinValue, now, steady));
        Assert.False(IpPeers.MayReturn(true, now.AddMinutes(-2), now, steady));
        Assert.True(IpPeers.MayReturn(true, now.AddMinutes(-3), now, steady));
        Assert.True(IpPeers.MayReturn(false, DateTime.MinValue, now, steady));
    }

    [Fact]
    public void Notes_go_and_come_whole_and_strangers_are_not_taken()
    {
        var n = Note("A#1", "1.2.3.4", true, 3);
        Assert.Equal(n, IpPeers.Unpack(IpPeers.Pack(n)));
        Assert.Null(IpPeers.Unpack("{\"Hello\":\"x\",\"Key\":\"A\"}"u8.ToArray()));
        Assert.Null(IpPeers.Unpack("bozuk"u8.ToArray()));
    }

    [Fact]
    public void Only_local_networks()
    {
        Assert.True(IpPeers.Local(IPAddress.Parse("192.168.42.130")));
        Assert.True(IpPeers.Local(IPAddress.Parse("10.0.0.5")));
        Assert.False(IpPeers.Local(IPAddress.Parse("104.28.248.171")));
        Assert.Equal(IPAddress.Parse("192.168.42.255"), IpPeers.BroadcastOf(IPAddress.Parse("192.168.42.130"), IPAddress.Parse("255.255.255.0")));
    }
}
