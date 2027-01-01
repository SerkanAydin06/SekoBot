using System.Buffers;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MQTTnet.Protocol;
using MQTTnet.Server;
using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>
/// The message server of <see cref="LiveLine"/> inside PARDUS, on the one computer the user chose (the user 2026-12-23): it
/// listens on this computer alone, and Cloudflare's own program brings the other machines' lines to it (a "quick tunnel":
/// an address of its own, no account). Who doesn't know the key-made path gets "not found"; the login is checked after that.
/// </summary>
internal sealed class LiveHost : IAsyncDisposable
{
    private const int MostGuests = 60, MostHead = 8 * 1024;

    private readonly MqttServer _server;
    private readonly TcpListener _door;
    private readonly CancellationTokenSource _stop = new();
    private readonly string _place;
    private int _guests;

    /// <summary>The server itself, for this computer's own line.</summary>
    public int Port { get; }
    /// <summary>The door the tunnel comes to.</summary>
    public int DoorPort => ((IPEndPoint)_door.LocalEndpoint).Port;

    private LiveHost(LiveLink link, int doorPort)
    {
        _door = new TcpListener(IPAddress.Loopback, doorPort);
        _place = "/" + link.Place;
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        Port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        _server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint()
            .WithDefaultEndpointBoundIPAddress(IPAddress.Loopback).WithDefaultEndpointBoundIPV6Address(IPAddress.None).WithDefaultEndpointPort(Port).Build());
        _server.ValidatingConnectionAsync += e =>
        {
            if (!Same(e.UserName, link.User) || !Same(e.Password, link.Password))
                e.ReasonCode = MqttConnectReasonCode.BadUserNameOrPassword;
            return Task.CompletedTask;
        };
    }

    private static bool Same(string? said, string right) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(said ?? ""), Encoding.UTF8.GetBytes(right));

    /// <summary>At the port a tunnel left running comes to (0: any).</summary>
    public static async Task<LiveHost> StartAsync(LiveLink link, int doorPort = 0)
    {
        var host = new LiveHost(link, doorPort);
        try
        {
            await host._server.StartAsync();
            host._door.Start();
        }
        catch
        {
            await host.DisposeAsync();
            throw;
        }
        Background.Forget(Task.Run(host.DoorAsync), "Anlık takip sunucusu");
        return host;
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _door.Stop();
        try { await _server.StopAsync(); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or SocketException) { }
        _server.Dispose();
    }

    private async Task DoorAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient guest;
            try { guest = await _door.AcceptTcpClientAsync(_stop.Token); }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException or InvalidOperationException)
            {
                if (_stop.IsCancellationRequested)
                    return;
                await Task.Delay(500);
                continue;
            }
            Background.Forget(Task.Run(async () =>
            {
                using (guest)
                    try
                    {
                        if (Interlocked.Increment(ref _guests) <= MostGuests)
                            await GuestAsync(guest);
                    }
                    catch (Exception ex) when (ex is IOException or SocketException or WebSocketException or OperationCanceledException or ObjectDisposedException or InvalidOperationException) { }
                    finally { Interlocked.Decrement(ref _guests); }
            }), "Anlık takip sunucusu");
        }
    }

    /// <summary>One guest: "is it there" (the tunnel's own check), or a WebSocket carried to the server as it is.</summary>
    private async Task GuestAsync(TcpClient guest)
    {
        guest.NoDelay = true;
        var stream = guest.GetStream();
        string head;
        using (var most = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
        {
            most.CancelAfter(TimeSpan.FromSeconds(10));
            head = await HeadAsync(stream, most.Token);
        }
        string path = head.Split("\r\n")[0].Split(' ') is ["GET", var p, ..] ? p : "";
        if (path == _place + "/ok")
            await AnswerAsync("200 OK", "ok");
        else if (path != _place + "/m" || Header(head, "Sec-WebSocket-Key") is not { Length: > 0 } key)
            await AnswerAsync("404 Not Found", "");
        else
        {
            // RFC 6455: the key with the fixed text, hashed, shows this is a WebSocket's server.
            string accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Protocol: mqtt\r\nSec-WebSocket-Accept: " + accept + "\r\n\r\n"), _stop.Token);
            using var web = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true, SubProtocol = "mqtt", KeepAliveInterval = TimeSpan.FromSeconds(30) });
            using var inside = new TcpClient { NoDelay = true };
            await inside.ConnectAsync(IPAddress.Loopback, Port, _stop.Token);
            using var end = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            var both = new[] { InAsync(web, inside.GetStream(), end.Token), OutAsync(web, inside.GetStream(), end.Token) };
            await Task.WhenAny(both);
            end.Cancel();
            try { await Task.WhenAll(both); }
            catch (Exception ex) when (ex is IOException or SocketException or WebSocketException or OperationCanceledException or ObjectDisposedException) { }
        }

        async Task AnswerAsync(string status, string text) =>
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/plain\r\nCache-Control: no-store\r\nContent-Length: {text.Length}\r\nConnection: close\r\n\r\n{text}"), _stop.Token);
    }

    private static async Task InAsync(WebSocket web, NetworkStream inside, CancellationToken stop)
    {
        var part = new byte[16 * 1024];
        while (await web.ReceiveAsync(part.AsMemory(), stop) is { MessageType: not WebSocketMessageType.Close } got)
            await inside.WriteAsync(part.AsMemory(0, got.Count), stop);
    }

    private static async Task OutAsync(WebSocket web, NetworkStream inside, CancellationToken stop)
    {
        var part = new byte[16 * 1024];
        while (await inside.ReadAsync(part, stop) is > 0 and var n)
            await web.SendAsync(part.AsMemory(0, n), WebSocketMessageType.Binary, true, stop);
    }

    /// <summary>The request's head, byte by byte to its empty line: what follows belongs to the WebSocket.</summary>
    private static async Task<string> HeadAsync(NetworkStream stream, CancellationToken stop)
    {
        var all = new List<byte>(1024);
        var one = new byte[1];
        while (all.Count < MostHead)
        {
            if (await stream.ReadAsync(one, stop) == 0)
                break;
            all.Add(one[0]);
            if (all.Count >= 4 && one[0] == '\n' && all[^2] == '\r' && all[^3] == '\n')
                return Encoding.ASCII.GetString([.. all]);
        }
        throw new IOException("İstek yarım kaldı");
    }

    internal static string? Header(string head, string name) =>
        head.Split("\r\n").Skip(1).FirstOrDefault(l => l.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase)) is { } line ? line[(name.Length + 1)..].Trim() : null;
}

/// <summary>Cloudflare's own program (cloudflared): taken once from its release, checked, and run beside PARDUS.
/// An update leaves it running and the new PARDUS goes on with it: a new address takes Cloudflare minutes to open.</summary>
internal sealed class LiveTunnel : IDisposable
{
    // One release we know, with its sum: another file under that name isn't run. Cloudflare serves a release for a year.
    private const string Release = "2026.12.2", Sum = "6957105acaf646bd45a85f651057bde93738a7124dc41d6324f8abfe530a7264";
    private const string Source = "https://github.com/cloudflare/cloudflared/releases/download/" + Release + "/cloudflared-windows-amd64.exe";

    /// <summary>The tunnel this computer has, kept for the next PARDUS.</summary>
    internal sealed record Kept(int Pid, int Port, string Address);

    /// <summary>PARDUS closes only to open again (an update): the tunnel stays.</summary>
    public static volatile bool Stay;

    private readonly Process _process;
    private readonly string _root;
    private readonly int _port;

    /// <summary>"" until Cloudflare gave one.</summary>
    public string Address { get; private set; } = "";
    public bool Alive => !_process.HasExited;

    private static string KeptPath(string root) => Path.Combine(root, "araclar", "tunel.json");
    private static string LogPath(string root) => Path.Combine(root, "araclar", "tunel.log");

    public static string ProgramPath(string root) => Path.Combine(root, "araclar", "cloudflared-" + Release + ".exe");

    /// <summary>The program, on this computer from now on.</summary>
    public static async Task<string> ProgramAsync(string root, CancellationToken stop)
    {
        string path = ProgramPath(root);
        if (File.Exists(path) && await RightAsync(path, stop))
            return path;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string half = path + ".tmp";
        using (var web = new HttpClient { Timeout = Timeout.InfiniteTimeSpan })
        await using (var from = await web.GetStreamAsync(Source, stop))
        await using (var to = File.Create(half))
            await from.CopyToAsync(to, stop);
        if (!await RightAsync(half, stop))
        {
            File.Delete(half);
            throw new IOException("Cloudflare programı eksik ya da yanlış indi.");
        }
        File.Move(half, path, true);
        return path;
    }

    private static async Task<bool> RightAsync(string path, CancellationToken stop)
    {
        await using var file = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(file, stop)) == Sum;
    }

    private LiveTunnel(string root, Process process, int port, string address)
    {
        (_root, _process, _port, Address) = (root, process, port, address);
        AppDomain.CurrentDomain.ProcessExit += Closing;
    }

    private void Closing(object? sender, EventArgs e)
    {
        if (!Stay)
            End();
    }

    /// <summary>The one left running by the PARDUS before this; null: none (what is left of it is ended).</summary>
    public static LiveTunnel? Left(string root, out int port)
    {
        port = 0;
        try
        {
            if (!File.Exists(KeptPath(root)) || JsonSerializer.Deserialize<Kept>(File.ReadAllText(KeptPath(root))) is not { Address: not null } kept)
                return null;
            var process = Process.GetProcessById(kept.Pid);
            // Windows gives a number again: only our own program.
            if (!string.Equals(process.MainModule?.FileName, Path.GetFullPath(ProgramPath(root)), StringComparison.OrdinalIgnoreCase))
                return null;
            var tunnel = new LiveTunnel(root, process, kept.Port, kept.Address);
            if (kept.Address.Length > 0)
            {
                port = kept.Port;
                return tunnel;
            }
            tunnel.Dispose();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return null;
    }

    public static LiveTunnel Open(string root, string program, int port)
    {
        string log = LogPath(root);
        File.Delete(log);
        var start = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(program)! };
        foreach (string arg in new[] { "tunnel", "--no-autoupdate", "--logfile", log, "--url", "http://127.0.0.1:" + port })
            start.ArgumentList.Add(arg);
        var tunnel = new LiveTunnel(root, Process.Start(start)!, port, "");
        tunnel.Keep();
        return tunnel;
    }

    private void Keep() => Trouble.WriteSafely(KeptPath(_root), JsonSerializer.Serialize(new Kept(_process.Id, _port, Address)));

    /// <summary>"… https://two-or-more-words.trycloudflare.com …" → the name.</summary>
    internal static string? AddressIn(string line) =>
        Regex.Match(line, @"https://([a-z0-9]+(?:-[a-z0-9]+)+\.trycloudflare\.com)") is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>Waits for the address and the line to Cloudflare.</summary>
    public async Task ConnectAsync(CancellationToken stop)
    {
        for (int i = 0; i < 90; i++)
        {
            string log = "";
            try
            {
                using var file = new FileStream(LogPath(_root), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(file);
                log = await reader.ReadToEndAsync(stop);
            }
            catch (IOException) { }
            if (AddressIn(log) is { } address && log.Contains("Registered tunnel connection"))
            {
                Address = address;
                Keep();
                return;
            }
            if (!Alive)
                break;
            await Task.Delay(500, stop);
        }
        throw new IOException("Cloudflare tüneli açmadı.");
    }

    private void End()
    {
        try
        {
            if (!_process.HasExited)
                _process.Kill();
            File.Delete(KeptPath(_root));
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        AppDomain.CurrentDomain.ProcessExit -= Closing;
        End();
        _process.Dispose();
    }
}
