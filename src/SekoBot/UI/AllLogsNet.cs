using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace SekoBot.UI;

/// <summary>What a bot sends at once: its new log lines, and now and then its state.</summary>
/// <param name="Shows">It knows "the screen too" (an older PARDUS would take that answer for a broken line).</param>
/// <param name="Screen">Its game's picture (JPEG), when it was asked for.</param>
/// <param name="Ask">Nothing but a question: the last line the computer has of this bot (an older PARDUS just says "taken").</param>
internal sealed record BotNews(string Name, string[] Lines, BotCard? Card, string Before = "", VideoPiece? Video = null,
    bool Shows = false, byte[]? Screen = null, bool Ask = false);

/// <summary>
/// The bots' logs over VMware's own network (the machines' shared folders needed VMware Tools, which didn't answer in the
/// user's machines): the computer listens on its address there only (VMnet8, the NAT network: nobody from the internet or
/// the home network reaches it), and a machine finds it by itself, as the NAT network's gateway is x.x.x.2 and the
/// computer x.x.x.1. Only logs are taken, only into one folder; nothing is sent back but "taken" (or "taken, and show your screen") and, asked for, the last line of the bot's own log.
/// </summary>
internal static class AllLogsNet
{
    public const int Port = 47811;
    internal const string Hello = "PARDUS-GUNLUK-1\n", RuleName = "PARDUS gunluk";
    internal const int MostBytes = 4 * 1024 * 1024;
    private const int MostBots = 40;
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(90);

    /// <summary>How the listening goes, for the window while no bot is heard of.</summary>
    public static volatile string State = "";
    private static volatile bool _ruleAsked;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> TookAt = new();

    /// <summary>This bot's news came here over the local network just now.</summary>
    internal static bool TookLately(string name) => TookAt.TryGetValue(name, out var at) && DateTime.UtcNow - at < TimeSpan.FromSeconds(30);

    // ── The computer ──

    /// <summary>The computer's address on VMware's NAT network; null: no VMware here (a machine in VMware hasn't this adapter).</summary>
    public static IPAddress? HostAddress() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.Description.Contains("VMware Virtual Ethernet Adapter", StringComparison.OrdinalIgnoreCase)
                        && (n.Description + n.Name).Contains("VMnet8", StringComparison.OrdinalIgnoreCase))
            .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address)
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);

    /// <summary>The firewall's permission: this program, this port, this address, only from that network.</summary>
    internal static string RuleArguments(string program, IPAddress address) =>
        $"advfirewall firewall add rule name=\"{RuleName}\" dir=in action=allow program=\"{program}\" protocol=TCP " +
        $"localport={Port} localip={address} remoteip={Network(address)} profile=any";

    internal static string Network(IPAddress address)
    {
        var b = address.GetAddressBytes();
        return $"{b[0]}.{b[1]}.{b[2]}.0/24";
    }

    private static bool HasRule(IPAddress address)
    {
        var (code, text) = Netsh($"advfirewall firewall show rule name=\"{RuleName}\" verbose");
        return code == 0 && text.Contains(address.ToString()) && text.Contains(Environment.ProcessPath ?? "?", StringComparison.OrdinalIgnoreCase);
    }

    private static (int Code, string Text) Netsh(string arguments)
    {
        using var p = Process.Start(new ProcessStartInfo("netsh.exe", arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        string text = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, text);
    }

    /// <summary>The user pressed "Tüm günlükler": the permission added when it isn't there (the user allowed it 2026-12-20).</summary>
    public static void Allow()
    {
        try
        {
            if (HostAddress() is not { } address || Environment.ProcessPath is not { } program || HasRule(address))
                return;
            string delete = $"advfirewall firewall delete rule name=\"{RuleName}\"", add = RuleArguments(program, address);
            using var me = WindowsIdentity.GetCurrent();
            if (new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator))
            {
                Netsh(delete); // an older one of ours (another address or folder)
                Netsh(add);
            }
            else
            {
                // Windows asks the user; an older rule of ours stays beside the new one.
                using var p = Process.Start(new ProcessStartInfo("netsh.exe", add) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
                p?.WaitForExit();
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NetworkInformationException)
        {
            Background.Quiet("Güvenlik duvarı izni", ex); // refused: the window says so
        }
        finally { _ruleAsked = true; }
    }

    /// <summary>Listens as long as this PARDUS is open (another PARDUS window listening already: waits for its turn).</summary>
    public static async Task ListenAsync(string folder)
    {
        while (true)
        {
            try
            {
                if (HostAddress() is not { } address)
                    State = "VMware'in iç ağı (VMnet8) bu bilgisayarda bulunamadı.";
                else if (!HasRule(address)) // never without it: Windows would ask with a window of its own
                    State = _ruleAsked ? "Güvenlik duvarı izni eklenemedi: PARDUS'u yönetici olarak açıp yeniden dene." : "";
                else
                {
                    var listener = new TcpListener(address, Port) { ExclusiveAddressUse = true };
                    listener.Start();
                    State = $"Botlar bekleniyor ({address}).";
                    Directory.CreateDirectory(folder);
                    await ServeAsync(listener, folder, CancellationToken.None);
                }
            }
            catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
            {
                State = "Botlar bekleniyor (açık olan öbür PARDUS dinliyor).";
            }
            catch (Exception ex)
            {
                State = "Dinlenemedi: " + ex.Message;
                Background.Quiet("Tüm günlükler", ex);
            }
            await Task.Delay(TimeSpan.FromSeconds(10));
        }
    }

    internal static async Task ServeAsync(TcpListener listener, string folder, CancellationToken stop)
    {
        using (listener)
            while (!stop.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(stop);
                Background.Forget(Task.Run(() => TakeAsync(client, folder, stop), CancellationToken.None), "Tüm günlükler (bot bağlantısı)");
            }
    }

    private static async Task TakeAsync(TcpClient client, string folder, CancellationToken stop)
    {
        using (client)
            try
            {
                var stream = client.GetStream();
                await stream.WriteAsync(Encoding.ASCII.GetBytes(Hello), stop);
                var size = new byte[4];
                while (true)
                {
                    using var quiet = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    quiet.CancelAfter(Quiet);
                    await stream.ReadExactlyAsync(size, quiet.Token);
                    int n = BinaryPrimitives.ReadInt32LittleEndian(size);
                    if (n is <= 0 or > MostBytes)
                        return;
                    var bytes = new byte[n];
                    await stream.ReadExactlyAsync(bytes, quiet.Token);
                    if (JsonSerializer.Deserialize<BotNews>(bytes) is not { Name.Length: > 0 and <= 40, Lines: not null } news)
                        return;
                    string name = AllLogs.SafeName(news.Name);
                    if (!File.Exists(Path.Combine(folder, name + AllLogs.StatusEnd)) && Directory.GetFiles(folder, "*" + AllLogs.LogEnd).Length >= MostBots)
                        return;
                    if (news.Ask)
                    {
                        TookAt[name] = DateTime.UtcNow; // the message server waits: its newer lines first would hide the gap
                        var last = Encoding.UTF8.GetBytes(AllLogs.LastSaved(folder, name) ?? "");
                        var answer = new byte[5 + last.Length];
                        answer[0] = 4;
                        BinaryPrimitives.WriteInt32LittleEndian(answer.AsSpan(1), last.Length);
                        last.CopyTo(answer, 5);
                        await stream.WriteAsync(answer, quiet.Token);
                        continue;
                    }
                    AllLogs.Save(folder, news with { Name = name, Before = AllLogs.SafeName(news.Before ?? "") });
                    TookAt[name] = DateTime.UtcNow;
                    bool video = news.Video is { } piece && VideoPost.Save(Path.Combine(Path.GetDirectoryName(folder)!, "videolar"), piece);
                    if (news.Screen != null)
                        ScreenAsk.Save(ScreenAsk.LocalShot(folder, name), news.Screen);
                    // 2: the video's piece too (an older PARDUS never says it); 3: somebody looks at its screen.
                    byte said = (byte)(video ? 2 : news.Shows && ScreenAsk.Wanted(folder, name) ? 3 : 1);
                    await stream.WriteAsync(new[] { said }, quiet.Token);
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException or JsonException or UnauthorizedAccessException or ObjectDisposedException)
            {
                // Closed, gone quiet, or not a PARDUS: it comes again by itself.
            }
    }

    // ── The machine ──

    /// <summary>Where the computer would be, seen from a machine on VMware's NAT network.</summary>
    public static IPAddress? ComputerSeenFromHere() =>
        NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up)
            .SelectMany(n => n.GetIPProperties().GatewayAddresses).Select(g => Computer(g.Address)).FirstOrDefault(a => a != null);

    /// <summary>x.x.x.2 → x.x.x.1 (VMware's NAT); null for any other gateway, a home router's too.</summary>
    internal static IPAddress? Computer(IPAddress gateway)
    {
        var b = gateway.GetAddressBytes();
        bool home = b.Length == 4 && (b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] is >= 16 and < 32 || b[0] == 10);
        return home && b[3] == 2 ? new IPAddress([b[0], b[1], b[2], 1]) : null;
    }

    /// <summary>A line to the computer; it must greet as a PARDUS first, else nothing is sent.</summary>
    internal sealed class Line : IDisposable
    {
        private readonly TcpClient _client = new() { SendTimeout = 5000, ReceiveTimeout = 5000 };
        private readonly NetworkStream _stream;

        public Line(IPAddress computer, int port = Port, TimeSpan? most = null)
        {
            try
            {
                // Cancelled, not left behind: a connection given up on told of itself later as an "unexpected error" in the log.
                using var wait = new CancellationTokenSource(most ?? TimeSpan.FromSeconds(4));
                _client.ConnectAsync(computer, port, wait.Token).AsTask().GetAwaiter().GetResult();
                _stream = _client.GetStream();
                var hello = new byte[Hello.Length];
                _stream.ReadExactly(hello);
                if (Encoding.ASCII.GetString(hello) != Hello)
                    throw new IOException("Karşıdaki PARDUS değil");
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException)
            {
                _client.Dispose();
                throw new IOException("Bilgisayar cevap vermedi", ex);
            }
            catch
            {
                _client.Dispose();
                throw;
            }
        }

        /// <summary>The computer's last answer: somebody looks at this machine's screen.</summary>
        public bool ScreenWanted { get; private set; }

        private void Write(BotNews news)
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(news);
            var all = new byte[4 + json.Length];
            BinaryPrimitives.WriteInt32LittleEndian(all, json.Length);
            json.CopyTo(all, 4);
            _stream.Write(all);
        }

        /// <summary>Back only when the computer has it written.</summary>
        public void Send(BotNews news) => SendAll(news);

        /// <summary>True: the video's piece was taken too.</summary>
        public bool SendAll(BotNews news)
        {
            Write(news);
            int said = _stream.ReadByte();
            if (said is not (1 or 2 or 3))
                throw new IOException("Bağlantı kapandı");
            if (news.Video == null)
                ScreenWanted = said == 3;
            return said == 2;
        }

        /// <summary>The last line the computer has of this bot; null: none, or an older PARDUS that doesn't tell.</summary>
        public string? LastThere(string name)
        {
            Write(new BotNews(name, [], null, Ask: true));
            if (_stream.ReadByte() is var said && said != 4)
                return said is 1 or 2 or 3 ? null : throw new IOException("Bağlantı kapandı");
            var size = new byte[4];
            _stream.ReadExactly(size);
            int n = BinaryPrimitives.ReadInt32LittleEndian(size);
            if (n is < 0 or > 64 * 1024)
                throw new IOException("Anlaşılmayan cevap");
            var line = new byte[n];
            _stream.ReadExactly(line);
            return n == 0 ? null : Encoding.UTF8.GetString(line);
        }

        public void Dispose() => _client.Dispose();
    }
}
