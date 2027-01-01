using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using SekoBot.Config;

namespace SekoBot.Native;

/// <summary>
/// The main computer's side of <see cref="RemoteCare"/>: its signing key (readable by this Windows user alone), and a folder
/// where what is wanted is put as a small file: "istek\x.json" is done and answered in "cevap\x.json" (what was fetched in
/// "cevap\x.bin").
/// </summary>
internal sealed class CareDesk(string root, Func<CareOrder, Func<CareSaid, bool>, TimeSpan, Task<bool>> send, string from)
{
    internal const string KeyFile = "bakim-anahtari.txt", Folder = "bakim";
    /// <param name="To">A bot's or a computer's name.</param>
    /// <param name="File">For "koy": the file here.</param>
    internal sealed record Wish(string To = "", string Do = "", string Path = "", string Text = "", string File = "", int Seconds = 0);
    internal sealed record Reply(bool Ok, string Text, string? File = null, List<Machine>? Machines = null);
    internal sealed record Machine(string Run, string Name, string Computer, string Version);
    private static readonly JsonSerializerOptions Plain = new() { WriteIndented = true, PropertyNameCaseInsensitive = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private ECDsa? _key;

    private ECDsa Key()
    {
        if (_key != null)
            return _key;
        string path = System.IO.Path.Combine(root, KeyFile);
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        if (System.IO.File.Exists(path))
            // Not opened (another Windows user): an error, never a new key in its place: the machines know the old one.
            key.ImportPkcs8PrivateKey(Convert.FromBase64String(Secret.Unprotect(System.IO.File.ReadAllText(path)) is { Length: > 0 } kept ? kept : throw new CryptographicException("Bakım anahtarı açılamadı.")), out _);
        else
            Trouble.WriteSafely(path, Secret.Protect(Convert.ToBase64String(key.ExportPkcs8PrivateKey())));
        return _key = key;
    }

    /// <summary>What the machines know this computer by (its key made the first time).</summary>
    internal static string PublicKey(string root) =>
        Convert.ToBase64String(new CareDesk(root, (_, _, _) => Task.FromResult(false), "").Key().ExportSubjectPublicKeyInfo());

    /// <summary>A new key; the old one (this Windows can't open it) is put aside. Machines that know the old one have to be
    /// told: switched off and on there.</summary>
    internal static void Renew(string root)
    {
        string path = System.IO.Path.Combine(root, KeyFile);
        if (System.IO.File.Exists(path))
            System.IO.File.Move(path, path + ".eski", overwrite: true);
    }

    internal CareOrder Sign(CareAsk ask)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(ask);
        lock (Plain)
            return new(body, Key().SignData(body, HashAlgorithmName.SHA256), Convert.ToBase64String(Key().ExportSubjectPublicKeyInfo()), from);
    }

    private static string NewId() => Guid.NewGuid().ToString("N");

    internal async Task<List<Machine>> WhoAsync()
    {
        var all = new List<Machine>();
        await send(Sign(new(NewId(), "*", "kimler")), s => { lock (all) all.Add(new(s.Run, s.Name, s.Machine, s.Text)); return false; }, TimeSpan.FromSeconds(3));
        lock (all)
            return [.. all.OrderBy(m => m.Name)];
    }

    private async Task<CareSaid?> AskAsync(CareAsk ask, TimeSpan most)
    {
        CareSaid? said = null;
        await send(Sign(ask), s => { said = s; return true; }, most);
        return said;
    }

    internal async Task<Reply> DoAsync(Wish wish, string answerFile)
    {
        var there = await WhoAsync();
        if (wish.Do == "kimler")
            return new(true, $"{there.Count} makine", null, there);
        var meant = there.Where(m => m.Name.Equals(wish.To, StringComparison.OrdinalIgnoreCase)).ToList();
        if (meant.Count == 0)
            meant = there.Where(m => m.Computer.Equals(wish.To, StringComparison.OrdinalIgnoreCase) || m.Run == wish.To).ToList();
        if (meant.Count != 1)
            return new(false, meant.Count == 0 ? $"{wish.To} cevap vermiyor (kapalı ya da eski sürüm)." : $"{wish.To} adında {meant.Count} makine var; Run ile seç.", null, there);
        string to = meant[0].Run;
        const string Silent = "Cevap gelmedi.";
        if (wish.Do == "oku")
        {
            long size = 1, at = 0;
            using (var file = System.IO.File.Create(answerFile))
                while (at < size)
                {
                    if (await AskAsync(new(NewId(), to, "oku", wish.Path, From: at, Count: RemoteCare.Part), TimeSpan.FromSeconds(60)) is not { } part)
                        return new(false, Silent);
                    if (!part.Ok || part.Data == null)
                        return new(false, part.Text);
                    if (part.Data.Length == 0)
                        break;
                    await file.WriteAsync(part.Data);
                    (at, size) = (at + part.Data.Length, part.Size);
                }
            return new(true, $"{at} bayt", answerFile);
        }
        if (wish.Do == "koy")
        {
            string transfer = NewId();
            using var file = System.IO.File.OpenRead(wish.File);
            var buffer = new byte[RemoteCare.Part];
            long at = 0;
            do
            {
                int got = await file.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false);
                if (await AskAsync(new(NewId(), to, "koy", Text: transfer, Data: buffer[..got], From: at), TimeSpan.FromSeconds(60)) is not { } took)
                    return new(false, Silent);
                if (!took.Ok)
                    return new(false, took.Text);
                at += got;
            } while (at < file.Length);
            file.Position = 0;
            string sum = Convert.ToHexString(await SHA256.HashDataAsync(file));
            return await AskAsync(new(NewId(), to, "bitir", wish.Path, transfer + "|" + sum), TimeSpan.FromSeconds(60)) is { } done ? new(done.Ok, done.Text) : new(false, Silent);
        }
        if (await AskAsync(new(NewId(), to, wish.Do, wish.Path, wish.Text, Seconds: wish.Seconds), TimeSpan.FromSeconds((wish.Seconds == 0 ? 60 : wish.Seconds) + 20)) is not { } said)
            return new(false, Silent);
        if (said.Data is { } data)
            await System.IO.File.WriteAllBytesAsync(answerFile, data);
        return new(said.Ok, said.Text, said.Data != null ? answerFile : null);
    }

    /// <summary>What was put in the folder since; each is done beside the others.</summary>
    internal async Task ServeAsync(CancellationToken stop)
    {
        string asks = System.IO.Path.Combine(root, Folder, "istek"), answers = System.IO.Path.Combine(root, Folder, "cevap");
        Directory.CreateDirectory(asks);
        Directory.CreateDirectory(answers);
        foreach (var old in new DirectoryInfo(answers).GetFiles().Where(f => DateTime.UtcNow - f.LastWriteTimeUtc > TimeSpan.FromDays(2)))
            try { old.Delete(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        for (; !stop.IsCancellationRequested; await Task.Delay(400, stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing))
            foreach (string file in Directory.GetFiles(asks, "*.json"))
            {
                Wish? wish;
                try
                {
                    bool late = DateTime.UtcNow - System.IO.File.GetLastWriteTimeUtc(file) > TimeSpan.FromMinutes(5);
                    wish = late ? null : JsonSerializer.Deserialize<Wish>(await System.IO.File.ReadAllTextAsync(file, stop), Plain);
                    System.IO.File.Delete(file);
                }
                catch (JsonException)
                {
                    System.IO.File.Delete(file);
                    wish = null;
                }
                catch (IOException) { continue; } // being written
                string name = System.IO.Path.GetFileNameWithoutExtension(file);
                Background.Forget(Task.Run(async () =>
                {
                    Reply reply;
                    try { reply = wish == null ? new(false, "İstek okunamadı ya da eskiydi.") : await DoAsync(wish, System.IO.Path.Combine(answers, name + ".bin")); }
                    catch (Exception ex) { reply = new(false, ex.Message); }
                    Trouble.WriteSafely(System.IO.Path.Combine(answers, name + ".json"), JsonSerializer.Serialize(reply, Plain));
                }, CancellationToken.None), "Uzaktan bakım isteği");
            }
    }
}
