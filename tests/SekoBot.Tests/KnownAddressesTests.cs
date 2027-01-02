using System.Net;
using System.Net.Sockets;
using SekoBot.Update;
using Xunit;

namespace SekoBot.Tests;

public class KnownAddressesTests
{
    private static readonly IPAddress Telegram = IPAddress.Parse("149.154.166.110");

    private static Task<IPAddress[]> NoSuchHost(string host, CancellationToken cancel) =>
        Task.FromException<IPAddress[]>(new SocketException((int)SocketError.HostNotFound));

    /// <summary>2027-01-02 11:51: names couldn't be looked up behind a VPN, everything else went on.</summary>
    [Fact]
    public async Task The_last_address_is_used_when_the_name_cannot_be_looked_up_after_a_restart_too()
    {
        string path = Path.Combine(Path.GetTempPath(), $"adres-{Guid.NewGuid():N}.json");
        try
        {
            new KnownAddresses(path, NoSuchHost).Reached("api.telegram.org", Telegram);
            var later = new KnownAddresses(path, NoSuchHost);
            Assert.Equal([Telegram], await later.FindAsync("api.telegram.org", default));
            await Assert.ThrowsAsync<SocketException>(() => later.FindAsync("api.github.com", default)); // never reached: told as it is
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task A_name_that_is_found_is_taken_as_found()
    {
        var other = IPAddress.Parse("149.154.167.220");
        var known = new KnownAddresses(null, (_, _) => Task.FromResult<IPAddress[]>([other]));
        known.Reached("api.telegram.org", Telegram);
        Assert.Equal([other], await known.FindAsync("api.telegram.org", default));
    }

    [Fact]
    public async Task A_lookup_that_hangs_is_not_waited_for_when_an_address_is_known()
    {
        var known = new KnownAddresses(null, async (_, cancel) => { await Task.Delay(Timeout.Infinite, cancel); return []; });
        known.Reached("api.telegram.org", Telegram);
        Assert.Equal([Telegram], await known.FindAsync("api.telegram.org", default).WaitAsync(KnownAddresses.LookUpMost * 3));
    }

    /// <summary>A whole request over the last known address, the name unknown to Windows.</summary>
    [Fact]
    public async Task A_request_goes_through_over_the_known_address()
    {
        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        try
        {
            var answer = Task.Run(async () =>
            {
                using var guest = await server.AcceptTcpClientAsync();
                var stream = guest.GetStream();
                int read = await stream.ReadAsync(new byte[4096]);
                await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 5\r\nConnection: close\r\n\r\ntamam"u8.ToArray());
                return read;
            });
            var known = new KnownAddresses(null, NoSuchHost);
            known.Reached("bilinmeyen.test", IPAddress.Loopback);
            using var web = new HttpClient(known.NewHandler());
            Assert.Equal("tamam", await web.GetStringAsync($"http://bilinmeyen.test:{((IPEndPoint)server.LocalEndpoint).Port}/").WaitAsync(TimeSpan.FromSeconds(15)));
            Assert.True(await answer > 0);
        }
        finally { server.Stop(); }
    }
}
