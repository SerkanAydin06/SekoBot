using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>
/// The message server the bots tell their news over at once (the user 2026-12-23: "çok daha hızlı ve anlık takip"): its
/// address and login, typed once and brought to the other computers by the private pool, and a key of our own: what goes
/// over the server is encrypted, the server's owner reads nothing of it.
/// </summary>
internal sealed record LiveLink(string Host, string User, string Password, string Key)
{
    /// <summary>In the data folder; shared through the pool.</summary>
    public const string FileName = "anlik.json";

    public static readonly LiveLink None = new("", "", "", "");

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Set => LooksRight(Host) && User.Length > 0 && Password.Length > 0 && KeyBytes(Key) != null;

    private static byte[]? KeyBytes(string key)
    {
        var bytes = new byte[32];
        return Convert.TryFromBase64String(key ?? "", bytes, out int n) && n == 32 ? bytes : null;
    }

    /// <summary>"mqtts://abc.s1.eu.hivemq.cloud:8883/" → the name alone.</summary>
    public static string Clean(string host)
    {
        host = host.Trim();
        int at = host.IndexOf("://", StringComparison.Ordinal);
        if (at >= 0)
            host = host[(at + 3)..];
        return host.Split('/', ':')[0].Trim().ToLowerInvariant();
    }

    public static bool LooksRight(string host) => Regex.IsMatch(host ?? "", @"^[a-z0-9]([a-z0-9-]*[a-z0-9])?(\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)+$");

    public static LiveLink Read(string root)
    {
        try
        {
            string path = Path.Combine(root, FileName);
            if (File.Exists(path) && JsonSerializer.Deserialize<LiveLink>(File.ReadAllText(path)) is { Host: not null, User: not null, Password: not null, Key: not null } link)
                return link;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return None;
    }

    /// <summary>Typed by the user; an empty password keeps the saved one, the key stays (the other computers have it).</summary>
    public static LiveLink Save(string root, string host, string user, string password)
    {
        var old = Read(root);
        var link = new LiveLink(Clean(host), user.Trim(), password.Length > 0 ? password : old.Password,
            KeyBytes(old.Key) != null ? old.Key : Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        Write(root, link);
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
