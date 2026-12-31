using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>
/// The message server the bots tell their news over at once (the user 2026-12-23: "çok daha hızlı ve anlık takip"): the
/// computer it runs on (<see cref="LiveHost"/>), the address the others reach it at now, a login made here and a key: what
/// goes over the line is encrypted. The private pool brings it to the other computers.
/// </summary>
/// <param name="Care">The main computer's public key for looking after the machines (<see cref="Native.RemoteCare"/>): a machine
/// takes on only that one.</param>
internal sealed record LiveLink(string Host, string User, string Password, string Key, string Server, string Care = "")
{
    /// <summary>In the data folder; shared through the pool.</summary>
    public const string FileName = "anlik.json";

    public static readonly LiveLink None = new("", "", "", "", "");

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Set => Server.Length > 0 && User.Length > 0 && Password.Length > 0 && KeyBytes(Key) != null;

    private static byte[]? KeyBytes(string key)
    {
        var bytes = new byte[32];
        return Convert.TryFromBase64String(key ?? "", bytes, out int n) && n == 32 ? bytes : null;
    }

    /// <summary>The others can reach it: its computer has said where.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Ready => Set && LooksRight(Host);

    public bool RunsOn(string machine) => Set && string.Equals(Server, machine, StringComparison.OrdinalIgnoreCase);

    public static bool LooksRight(string host) => Regex.IsMatch(host ?? "", @"^[a-z0-9]([a-z0-9-]*[a-z0-9])?(\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)+$");

    public static LiveLink Read(string root)
    {
        for (int i = 0; i < 4; i++)
            try
            {
                string path = Path.Combine(root, FileName);
                if (File.Exists(path) && JsonSerializer.Deserialize<LiveLink>(File.ReadAllText(path)) is { Host: not null, User: not null, Password: not null, Key: not null, Server: not null } link)
                    return link;
                break;
            }
            // Being written just now (by the pool): "off" for a moment would close the server.
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { Thread.Sleep(50); }
        return None;
    }

    /// <summary>The server runs on that computer from now on; the login and the key stay (the other computers have them).</summary>
    public static LiveLink TurnOn(string root, string machine)
    {
        var old = Read(root);
        string Made(int size) => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(size));
        var link = KeyBytes(old.Key) != null && old.User.Length > 0 && old.Password.Length > 0
            ? old with { Server = machine, Host = "", Care = "" }
            : new LiveLink("", Made(6), Made(24), Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), machine);
        Write(root, link);
        return link;
    }

    /// <summary>The server's computer: reached at this address now. False: it isn't this link's any more.</summary>
    public static bool Moved(string root, LiveLink link, string address)
    {
        var now = Read(root);
        if (now with { Host = "", Care = "" } != link with { Host = "", Care = "" })
            return false;
        if (now.Host != address)
            Write(root, now with { Host = address });
        return true;
    }

    /// <summary>The server's computer: the key its orders to the machines are signed with, for them to know it by.</summary>
    public static LiveLink Signed(string root, LiveLink link, string care)
    {
        if (link.Care == care)
            return link;
        Write(root, link = link with { Care = care });
        return link;
    }

    /// <summary>Off on every computer (the pool brings the empty address to them).</summary>
    public static void Off(string root) => Write(root, None);

    private static void Write(string root, LiveLink link)
    {
        Directory.CreateDirectory(root);
        Trouble.WriteSafely(Path.Combine(root, FileName), JsonSerializer.Serialize(link));
    }

    /// <summary>Our own place on the server: from the key, tells nothing.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Place => "p/" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("yer|" + Key)))[..16];

    private const int Nonce = 12, Tag = 16, Head = 1 + Nonce + Tag;

    /// <summary>Packed and encrypted; it opens only under the topic it was made for.</summary>
    public byte[] Close<T>(T said, string topic)
    {
        using var packed = new MemoryStream();
        using (var pack = new DeflateStream(packed, CompressionLevel.Fastest, leaveOpen: true))
            JsonSerializer.Serialize(pack, said);
        var plain = packed.ToArray();
        var all = new byte[Head + plain.Length];
        all[0] = 1;
        RandomNumberGenerator.Fill(all.AsSpan(1, Nonce));
        using var aes = new AesGcm(KeyBytes(Key)!, Tag);
        aes.Encrypt(all.AsSpan(1, Nonce), plain, all.AsSpan(Head), all.AsSpan(1 + Nonce, Tag), Encoding.UTF8.GetBytes(topic));
        return all;
    }

    /// <summary>Null: not ours, broken, or for another topic.</summary>
    public T? Open<T>(byte[] all, string topic) where T : class
    {
        if (all.Length <= Head || all[0] != 1 || all.Length > 8 * 1024 * 1024)
            return null;
        try
        {
            var plain = new byte[all.Length - Head];
            using var aes = new AesGcm(KeyBytes(Key)!, Tag);
            aes.Decrypt(all.AsSpan(1, Nonce), all.AsSpan(Head), all.AsSpan(1 + Nonce, Tag), plain, Encoding.UTF8.GetBytes(topic));
            using var open = new DeflateStream(new MemoryStream(plain), CompressionMode.Decompress);
            return JsonSerializer.Deserialize<T>(open);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or InvalidDataException) { return null; }
    }
}
