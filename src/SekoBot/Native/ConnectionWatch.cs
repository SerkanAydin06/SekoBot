using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace SekoBot.Native;

/// <summary>
/// The connection as the user wants to see it (the user: "bağlantı gücü ile IP bilgileri de gösterilsin"): the game's
/// server (the TCP connection its process holds, not a web one), the delay to it (ping every few seconds) and the
/// address this computer goes out to the internet with (asked of Cloudflare's 1.1.1.1 once a minute: only the address
/// is learned, nothing is sent). A change of that address while playing can close the game (a setting).
/// </summary>
internal sealed class ConnectionWatch : IDisposable
{
    /// <summary>The delay to the game's server is measured this often, the outside address asked this often.</summary>
    internal static readonly TimeSpan PingEvery = TimeSpan.FromSeconds(5), AddressEvery = TimeSpan.FromSeconds(5),
        // After a failed read (no internet, the service refusing so many asks): a while before the next one.
        AddressAfterFailure = TimeSpan.FromSeconds(30);

    private readonly CancellationTokenSource _cts = new();
    private readonly Func<uint> _gamePid;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    /// <summary>The game's server and the delay to it (null: not measured / no answer).</summary>
    public string Server { get; private set; } = "";
    public int? PingMs { get; private set; }
    /// <summary>The delays of the last minutes put together ("Analiz" → Ping).</summary>
    internal Bot.LinkMeter Meter { get; } = new();
    /// <summary>The VPN on this computer by its network card's name ("" none seen).</summary>
    public string Vpn { get; private set; } = "";
    private DateTime _vpnAt;
    /// <summary>The network card this computer goes out with: its name and MAC address (null until read, or none).</summary>
    public NetCard? Card { get; private set; }
    internal sealed record NetCard(string Name, string Mac);
    /// <summary>The address this computer is seen with on the internet ("" until known).</summary>
    public string PublicIp { get; private set; } = "";
    private long _addressReadAt;
    /// <summary>The internet answered within the last minute.</summary>
    public bool Online => Volatile.Read(ref _addressReadAt) is > 0 and var at && Environment.TickCount64 - at < 60_000;
    /// <summary>The game's connections were looked at (until then an empty <see cref="Server"/> says nothing).</summary>
    public bool Looked { get; private set; }
    /// <summary>The outside address changed (old, new): raised on the watch's own thread.</summary>
    public event Action<string, string>? AddressChanged;

    public ConnectionWatch(Func<uint> gamePid)
    {
        _gamePid = gamePid;
        Background.Run(() => Background.SuperviseAsync(_ => PingLoopAsync(), "Gecikme ölçümü", _cts.Token), "Gecikme ölçümü");
        Background.Run(() => Background.SuperviseAsync(_ => AddressLoopAsync(), "Dış IP takibi", _cts.Token), "Dış IP takibi");
    }

    /// <summary>How the delay reads: words, a share for a bar (1 = full), and how bad (0 good … 3 bad).</summary>
    public static (string Words, double Bars, int Level) Quality(int? ms) => ms switch
    {
        null => ("ölçülüyor", 0, 0),
        < 60 => ("Çok iyi", 1.0, 0),
        < 120 => ("İyi", 0.75, 1),
        < 250 => ("Zayıf", 0.5, 2),
        _ => ("Kötü", 0.25, 3),
    };

    /// <summary>The address in Cloudflare's trace answer ("ip=1.2.3.4" on a line); "" when none.</summary>
    internal static string AddressIn(string trace)
    {
        foreach (string line in trace.Split('\n'))
            if (line.StartsWith("ip=", StringComparison.Ordinal) && IPAddress.TryParse(line[3..].Trim(), out var ip))
                return ip.ToString();
        return "";
    }

    private static string VpnHere()
    {
        try
        {
            return VpnOf(NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback).Select(n => n.Name + " " + n.Description));
        }
        catch (NetworkInformationException) { return ""; }
    }

    private static NetCard? CardHere()
    {
        try
        {
            return CardOf(NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .Select(n => (n.Name, n.GetPhysicalAddress().ToString(), n.GetIPProperties().GatewayAddresses.Any(a => !a.Address.Equals(IPAddress.Any)))));
        }
        catch (NetworkInformationException) { return null; }
    }

    /// <summary>The card with a way out (a gateway) first: VMware's own cards on the computer have none. A VPN's card without a
    /// MAC address is left out.</summary>
    internal static NetCard? CardOf(IEnumerable<(string Name, string Mac, bool Gateway)> cards) =>
        cards.Where(c => c.Mac.Length == 12 && c.Mac.Any(x => x != '0')).OrderByDescending(c => c.Gateway)
            .Select(c => new NetCard(c.Name, UI.MachineInfo.Mac(c.Mac))).FirstOrDefault();

    /// <summary>Which VPN made one of these network cards.</summary>
    internal static string VpnOf(IEnumerable<string> cards)
    {
        (string Part, string Name)[] known = [("proton", "Proton"), ("windscribe", "Windscribe"), ("hotspot shield", "Hotspot Shield"), ("hotspotshield", "Hotspot Shield"), ("anchorfree", "Hotspot Shield"), ("hydra", "Hotspot Shield"),
            ("nordlynx", "NordVPN"), ("nordvpn", "NordVPN"), ("expressvpn", "ExpressVPN"), ("surfshark", "Surfshark"), ("mullvad", "Mullvad"), ("cloudflare warp", "WARP")];
        var all = cards.ToList();
        foreach (var (part, name) in known)
            if (all.Any(c => c.Contains(part, StringComparison.OrdinalIgnoreCase)))
                return name;
        // Whose it is isn't known: the card's own name with it, so it can be told by that.
        return all.FirstOrDefault(c => c.Contains("wireguard", StringComparison.OrdinalIgnoreCase) || c.Contains("wintun", StringComparison.OrdinalIgnoreCase)
            || c.Contains("TAP-", StringComparison.OrdinalIgnoreCase)) is { } other ? $"VPN ({(other.Length > 40 ? other[..40].Trim() : other)})" : "";
    }

    private async Task PingLoopAsync()
    {
        using var ping = new Ping();
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                uint pid = _gamePid();
                string server = pid != 0 ? GameServer(pid) : "";
                if (DateTime.UtcNow - _vpnAt > TimeSpan.FromMinutes(1))
                    (_vpnAt, Vpn, Card) = (DateTime.UtcNow, VpnHere(), CardHere());
                Server = server;
                Looked = true;
                if (server.Length > 0)
                {
                    var reply = await ping.SendPingAsync(server, 2000);
                    PingMs = reply.Status == IPStatus.Success ? (int)reply.RoundtripTime : null;
                    Meter.Add(DateTime.UtcNow, PingMs);
                }
                else
                    PingMs = null;
            }
            catch (Exception ex) when (ex is PingException or InvalidOperationException or ArgumentException) { PingMs = null; }
            try { await Task.Delay(PingEvery, _cts.Token); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task AddressLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            bool read = false;
            try
            {
                string now = AddressIn(await Http.GetStringAsync("https://1.1.1.1/cdn-cgi/trace", _cts.Token));
                read = now.Length > 0;
                // Only an address really read counts (a failed try is no change).
                if (now.Length > 0)
                {
                    string before = PublicIp;
                    PublicIp = now;
                    if (before.Length > 0 && before != now)
                        AddressChanged?.Invoke(before, now);
                    Volatile.Write(ref _addressReadAt, Environment.TickCount64);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException) { }
            // Every 5 s like the ping (the user 2026-12-21: the game closed sooner when the address changes).
            try { await Task.Delay(read ? AddressEvery : AddressAfterFailure, _cts.Token); }
            catch (OperationCanceledException) { return; }
        }
    }

    // ── The game's server: its process's TCP connections (the one not on a web port) ──

    [StructLayout(LayoutKind.Sequential)]
    private struct TcpRow
    {
        public uint State, LocalAddr, LocalPort, RemoteAddr, RemotePort, OwningPid;
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(nint table, ref int size, bool order, int af, int tableClass, uint reserved);

    private const int AfInet = 2, TcpTableOwnerPidConnections = 4;
    private const uint Established = 5;

    /// <summary>The address the game is playing on ("" when none).</summary>
    internal static string GameServer(uint pid)
    {
        int size = 0;
        GetExtendedTcpTable(0, ref size, false, AfInet, TcpTableOwnerPidConnections, 0);
        if (size <= 0)
            return "";
        nint buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buffer, ref size, false, AfInet, TcpTableOwnerPidConnections, 0) != 0)
                return "";
            int count = Marshal.ReadInt32(buffer);
            int rowSize = Marshal.SizeOf<TcpRow>();
            for (int i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<TcpRow>(buffer + 4 + i * rowSize);
                if (row.OwningPid != pid || row.State != Established)
                    continue;
                int port = (int)(((row.RemotePort & 0xFF) << 8) | ((row.RemotePort >> 8) & 0xFF));
                if (port is 80 or 443)
                    continue; // the game's web calls, not its server
                return new IPAddress(row.RemoteAddr).ToString();
            }
            return "";
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    public void Dispose() => _cts.Cancel();
}
