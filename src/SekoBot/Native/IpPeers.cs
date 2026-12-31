using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace SekoBot.Native;

/// <summary>
/// The user's machines tell each other their internet address (the user 2026-12-21: "tüm botların ip leri farklı olmalı,
/// aynı ise giriş yapılmaması lazım"): every 5 s each PARDUS says on the local networks (VMware's NAT network) its address,
/// its character and whether its game is in, and hears the others. A game isn't logged in while another machine is in
/// with the same address; two in with one address: the one in later goes out. Nothing but this short note is sent,
/// only to the local network (a broadcast never leaves it).
/// </summary>
internal sealed class IpPeers : IDisposable
{
    public const int Port = 47812;
    internal const string Hello = "PARDUS-IP-1", RuleName = "PARDUS ip";
    internal static readonly TimeSpan Every = TimeSpan.FromSeconds(5), Forgotten = TimeSpan.FromSeconds(20);

    /// <summary>What a PARDUS says of itself.</summary>
    internal sealed record Note(string Hello, string Key, string Machine, string Ip, string Character, bool InGame, DateTime InSinceUtc);

    /// <summary>Another PARDUS heard: its last note, when heard (local time).</summary>
    internal sealed record Peer(Note Said, DateTime HeardAt);

    private readonly string _key;
    private readonly CancellationTokenSource _cts = new();
    private readonly Dictionary<string, Peer> _peers = [];
    private readonly object _gate = new();
    private volatile Note? _mine;

    /// <summary>This PARDUS's key: its machine and its number there (two PARDUS on one machine are two).</summary>
    public string Key => _key;

    public IpPeers(string key)
    {
        _key = key;
        Background.Forget(Task.Run(HearAsync), "IP denetimi (dinleme)");
        Background.Forget(Task.Run(SayAsync), "IP denetimi (duyuru)");
    }

    /// <summary>What to say from now on (set by the window every 2 s).</summary>
    public void Tell(string ip, string character, bool inGame, DateTime inSinceUtc) =>
        _mine = new Note(Hello, _key, Environment.MachineName, ip, character, inGame, inSinceUtc);

    /// <summary>The others heard lately.</summary>
    public List<Peer> Others(DateTime now)
    {
        lock (_gate)
        {
            foreach (var old in _peers.Where(p => now - p.Value.HeardAt > Forgotten).Select(p => p.Key).ToList())
                _peers.Remove(old);
            return [.. _peers.Values];
        }
    }

    /// <summary>Another PARDUS in its game with this address (null: none, or the address not known).</summary>
    internal static Note? InWith(IEnumerable<Peer> others, string ip) =>
        ip.Length == 0 ? null : others.Select(p => p.Said).Where(n => n.InGame && n.Ip == ip).OrderBy(n => n.InSinceUtc).FirstOrDefault();

    /// <summary>The machine this one has to give way to by the user's setting (null: none, or several games allowed on one address).</summary>
    internal static Note? Blocks(bool forbidden, IEnumerable<Peer> others, string ip) => forbidden ? InWith(others, ip) : null;

    /// <summary>Closed for a clash: whether to open again (the address ours alone long enough, or one address allowed again).</summary>
    internal static bool MayReturn(bool forbidden, DateTime freeSince, DateTime now, TimeSpan steady) =>
        !forbidden || freeSince != DateTime.MinValue && now - freeSince >= steady;

    /// <summary>Both in with one address: the one in later goes (in at the same moment: the later key).</summary>
    internal static bool Yields(Note me, Note other) =>
        me.InSinceUtc > other.InSinceUtc || me.InSinceUtc == other.InSinceUtc && string.CompareOrdinal(me.Key, other.Key) > 0;

    internal static byte[] Pack(Note note) => JsonSerializer.SerializeToUtf8Bytes(note);

    internal static Note? Unpack(byte[] data)
    {
        try
        {
            return data.Length < 2048 && JsonSerializer.Deserialize<Note>(data) is { Hello: Hello, Key.Length: > 0 } note ? note : null;
        }
        catch (JsonException) { return null; }
    }

    private async Task HearAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                using var udp = new UdpClient(AddressFamily.InterNetwork);
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, Port));
                while (!_cts.IsCancellationRequested)
                {
                    var got = await udp.ReceiveAsync(_cts.Token);
                    if (!Local(got.RemoteEndPoint.Address) || Unpack(got.Buffer) is not { } note || note.Key == _key)
                        continue;
                    lock (_gate)
                        _peers[note.Key] = new Peer(note, DateTime.Now);
                }
            }
            catch (OperationCanceledException) { return; }
            catch (SocketException) { }
            catch (ObjectDisposedException) { return; }
            try { await Task.Delay(TimeSpan.FromSeconds(10), _cts.Token); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task SayAsync()
    {
        using var udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
        while (!_cts.IsCancellationRequested)
        {
            if (_mine is { } mine)
            {
                var data = Pack(mine);
                foreach (var to in Broadcasts())
                {
                    try { await udp.SendAsync(data, new IPEndPoint(to, Port), _cts.Token); }
                    catch (OperationCanceledException) { return; }
                    catch (SocketException) { }
                }
            }
            try { await Task.Delay(Every, _cts.Token); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>A home or VMware network address (10.x, 172.16–31.x, 192.168.x): nothing from farther is listened to.</summary>
    internal static bool Local(IPAddress address)
    {
        var b = address.MapToIPv4().GetAddressBytes();
        return b[0] == 10 || b[0] == 172 && b[1] is >= 16 and < 32 || b[0] == 192 && b[1] == 168;
    }

    /// <summary>The broadcast address of each local network this one is on (x.x.x.255 for a /24).</summary>
    internal static List<IPAddress> Broadcasts()
    {
        var all = new List<IPAddress>();
        try
        {
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up
                         && n.NetworkInterfaceType != NetworkInterfaceType.Loopback))
                foreach (var a in n.GetIPProperties().UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && Local(a.Address)))
                    if (BroadcastOf(a.Address, a.IPv4Mask) is { } b && !all.Contains(b))
                        all.Add(b);
        }
        catch (NetworkInformationException) { }
        return all;
    }

    internal static IPAddress? BroadcastOf(IPAddress address, IPAddress? mask)
    {
        var a = address.GetAddressBytes();
        var m = (mask ?? IPAddress.Parse("255.255.255.0")).GetAddressBytes();
        if (a.Length != 4 || m.Length != 4 || m.All(x => x == 0))
            return null;
        return new IPAddress([(byte)(a[0] | ~m[0]), (byte)(a[1] | ~m[1]), (byte)(a[2] | ~m[2]), (byte)(a[3] | ~m[3])]);
    }

    /// <summary>
    /// The firewall's permission for the notes (the user allowed it 2026-12-21): this program, this port, from the local
    /// networks only. Added only by a PARDUS running as administrator (no question on the screen); a rule there is kept.
    /// </summary>
    public static string? Allow()
    {
        try
        {
            if (Environment.ProcessPath is not { } program)
                return null;
            using var me = WindowsIdentity.GetCurrent();
            if (!new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator))
                return "PARDUS yönetici olarak çalışmıyor; güvenlik duvarı izni eklenemedi (öbür makineler duyulmayabilir).";
            var (code, text) = Netsh($"advfirewall firewall show rule name=\"{RuleName}\" verbose");
            if (code == 0 && text.Contains(program, StringComparison.OrdinalIgnoreCase))
                return null;
            Netsh($"advfirewall firewall delete rule name=\"{RuleName}\"");
            (code, _) = Netsh($"advfirewall firewall add rule name=\"{RuleName}\" dir=in action=allow program=\"{program}\" protocol=UDP " +
                              $"localport={Port} remoteip=localsubnet profile=any");
            return code == 0 ? "🌐 Güvenlik duvarına izin eklendi (IP denetimi, yalnız yerel ağ)." : "Güvenlik duvarı izni eklenemedi.";
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return "Güvenlik duvarı izni eklenemedi: " + ex.Message;
        }
    }

    private static (int Code, string Text) Netsh(string arguments)
    {
        using var p = Process.Start(new ProcessStartInfo("netsh.exe", arguments)
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 })!;
        string text = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, text);
    }

    public void Dispose() => _cts.Cancel();
}
