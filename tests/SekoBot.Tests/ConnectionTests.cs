using SekoBot.Native;
using Xunit;

namespace SekoBot.Tests;

public class ConnectionTests
{
    [Fact]
    public void The_address_is_read_from_cloudflares_answer()
    {
        Assert.Equal("85.105.10.20", ConnectionWatch.AddressIn("fl=12\nh=1.1.1.1\nip=85.105.10.20\nts=1\n"));
        Assert.Equal("", ConnectionWatch.AddressIn("<html>error</html>"));
    }

    [Fact]
    public void The_mac_shown_is_of_the_card_with_a_way_out()
    {
        Assert.Equal(new ConnectionWatch.NetCard("Ethernet", "74:56:3C:2B:28:5C"), ConnectionWatch.CardOf([("VMnet8", "005056C00008", false), ("VPN", "", true), ("Ethernet", "74563C2B285C", true)]));
        Assert.Equal(new ConnectionWatch.NetCard("Wi-Fi", "74:56:3C:2B:28:5D"), ConnectionWatch.CardOf([("Wi-Fi", "74563C2B285D", false)]));
        Assert.Null(ConnectionWatch.CardOf([("VPN", "", true), ("Sanal", "000000000000", true)]));
    }

    [Fact]
    public void The_delay_is_told_in_words()
    {
        Assert.Equal("Çok iyi", ConnectionWatch.Quality(45).Words);
        Assert.Equal("İyi", ConnectionWatch.Quality(70).Words);
        Assert.Equal(2, ConnectionWatch.Quality(180).Level);
        Assert.Equal("Kötü", ConnectionWatch.Quality(400).Words);
    }
}
