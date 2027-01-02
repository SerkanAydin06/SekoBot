using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using SekoBot.Config;

namespace SekoBot.Update;

/// <summary>
/// Where Telegram and GitHub were last reached, for when Windows can't look a name up. 2027-01-02 11:51, a machine behind a
/// VPN: the game and the live line went on, but "no such host is known" for api.telegram.org, and the user's commands weren't
/// read any more. Who answers is checked as ever (the certificate must be the name's own), so an old address can't mislead.
/// </summary>
internal sealed class KnownAddresses(string? path, Func<string, CancellationToken, Task<IPAddress[]>> lookUp)
{
    private static readonly KnownAddresses Shared = new(Path.Combine(ProfileStore.Directory, "son-adresler.json"), Dns.GetHostAddressesAsync);

    /// <summary>Waited for this long when an address is known from before.</summary>
    internal static readonly TimeSpan LookUpMost = TimeSpan.FromSeconds(4);
    /// <summary>One address that doesn't answer doesn't hold up the next.</summary>
    private static readonly TimeSpan ConnectMost = TimeSpan.FromSeconds(8);

    private readonly object _gate = new();
    private ConcurrentDictionary<string, string[]>? _known;
    private readonly ConcurrentDictionary<string, bool> _told = new();

    /// <summary>A handler for <see cref="HttpClient"/> that goes on with the last known address.</summary>
    public static SocketsHttpHandler Handler() => Shared.NewHandler();

    internal SocketsHttpHandler NewHandler() => new() { ConnectCallback = (context, cancel) => ConnectAsync(context.DnsEndPoint, cancel) };

    private ConcurrentDictionary<string, string[]> Known()
    {
        lock (_gate)
        {
            if (_known != null)
                return _known;
            try
            {
                if (path != null && File.Exists(path) && JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(path)) is { } kept)
                    return _known = new(kept.Where(k => k.Value != null), StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { Background.Quiet("Son adresler", ex); }
            return _known = new(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>The name's addresses: looked up, or those it was last reached at when that fails.</summary>
    internal async Task<IPAddress[]> FindAsync(string host, CancellationToken cancel)
    {
        if (IPAddress.TryParse(host, out var itself))
            return [itself];
        IPAddress[] before = Known().TryGetValue(host, out var kept) ? [.. kept.Select(k => IPAddress.TryParse(k, out var a) ? a : null).OfType<IPAddress>()] : [];
        try
        {
            var look = lookUp(host, cancel);
            var found = before.Length > 0 ? await look.WaitAsync(LookUpMost, cancel) : await look;
            if (found.Length > 0)
            {
                _told.TryRemove(host, out _);
                return found;
            }
        }
        catch (Exception ex) when (before.Length > 0 && ex is SocketException or TimeoutException)
        {
            if (_told.TryAdd(host, true))
                Background.Quiet($"{host} adı çözülemedi; son bilinen adresle deneniyor", ex);
        }
        return before.Length > 0 ? before : throw new SocketException((int)SocketError.HostNotFound);
    }

    /// <summary>It was reached at this address: kept (in the file only when it is a new one).</summary>
    internal void Reached(string host, IPAddress at)
    {
        string address = at.ToString();
        var known = Known();
        if (host == address || known.TryGetValue(host, out var kept) && kept.Contains(address))
            return;
        known[host] = [address, .. (kept ?? []).Take(2)];
        if (path == null)
            return;
        try
        {
            lock (_gate)
                Trouble.WriteSafely(path, JsonSerializer.Serialize(known.ToDictionary()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Background.Quiet("Son adresler", ex); }
    }

    private async ValueTask<Stream> ConnectAsync(DnsEndPoint to, CancellationToken cancel)
    {
        Exception? last = null;
        // (IPv4 first: behind a VPN the other one often leads nowhere.)
        foreach (var address in (await FindAsync(to.Host, cancel)).OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1))
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                using var most = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                most.CancelAfter(ConnectMost);
                await socket.ConnectAsync(new IPEndPoint(address, to.Port), most.Token);
                Reached(to.Host, address);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception ex)
            {
                socket.Dispose();
                // (Given up by the caller, or not a matter of the network: told as it is.)
                if (cancel.IsCancellationRequested || ex is not (SocketException or OperationCanceledException))
                    throw;
                last = ex;
            }
        }
        throw last as SocketException ?? new SocketException((int)SocketError.TimedOut);
    }
}
