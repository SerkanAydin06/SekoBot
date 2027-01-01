using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SekoBot.Config;

namespace SekoBot.Native;

/// <summary>Something the main computer wants done on a machine.</summary>
/// <param name="To">The run of the PARDUS meant; "*": who is there.</param>
/// <param name="Do">kimler, durum, liste, oku, koy, bitir, sil, tasi, klasor, calistir, masaustu, pardus.</param>
internal sealed record CareAsk(string Id, string To, string Do, string Path = "", string Text = "", byte[]? Data = null, long From = 0, int Count = 0, int Seconds = 0);
/// <param name="Body">The <see cref="CareAsk"/> as it was signed.</param>
internal sealed record CareOrder(byte[] Body, byte[] Sign, string Key, string From);
internal sealed record CareSaid(string Id, string Run, string Name, string Machine, bool Ok, string Text, byte[]? Data = null, long Size = 0);

/// <summary>
/// The user's machines looked after from the main computer (the user 2026-12-25: "dosya silip ekleyebilmen, tüm işlemleri
/// yapabilmen"): files, the state of Windows, commands. Beside the line's own encryption (every machine has that key) each
/// order is signed with a key only the main computer has; a machine takes on the one the shared pool names (<see
/// cref="UI.LiveLink.Care"/>: knowing the line's login isn't enough), keeps it and obeys no other. The
/// main computer itself obeys nobody. What is deleted or written over goes to a backup folder first, and everything done
/// stands in the machine's log.
/// </summary>
internal sealed class RemoteCare(string root, string run, Func<string> name, Action<string> log)
{
    internal sealed record Settings(bool On = true, string Key = "");
    internal const string SettingsFile = "bakim.json", BackupFolder = "bakim-yedek", ComingFolder = "bakim-gelen";
    internal const int Part = 1024 * 1024, MostText = 200_000;
    private static readonly TimeSpan KeepBackups = TimeSpan.FromDays(14);
    private readonly HashSet<string> _seen = [];
    private readonly SemaphoreSlim _few = new(4);
    private string _refused = "";

    // ── Who may ask ──

    internal static Settings Read(string root)
    {
        try
        {
            string path = Path.Combine(root, SettingsFile);
            return File.Exists(path) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? new(false) : new();
        }
        // Can't be read: nobody is obeyed.
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new(false); }
    }

    /// <summary>Switched by the user on the machine; off forgets the main computer too (a new one can be taken on).</summary>
    internal static void Switch(string root, bool on) => Trouble.WriteSafely(Path.Combine(root, SettingsFile), JsonSerializer.Serialize(new Settings(on)));

    /// <summary>A few letters of the key, to be compared by eye.</summary>
    internal static string Print(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..8];

    /// <summary>The order if it is for this PARDUS, really the main computer's, and new; null: nothing is done or said.</summary>
    internal CareAsk? Open(CareOrder order)
    {
        try
        {
            if (JsonSerializer.Deserialize<CareAsk>(order.Body) is not { Id.Length: > 0, To: not null, Do: not null, Path: not null, Text: not null } ask || ask.To != run && !(ask.To == "*" && ask.Do == "kimler"))
                return null;
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(order.Key), out _);
            if (!key.VerifyData(order.Body, order.Sign, HashAlgorithmName.SHA256))
                return null;
            lock (_seen)
            {
                var now = Read(root);
                if (!now.On)
                    return null;
                if (now.Key.Length == 0)
                {
                    string main = UI.LiveLink.Read(root).Care;
                    if (main != order.Key)
                    {
                        // Told once while the key is awaited and once more when it turns out to be somebody else's.
                        if (_refused != main + "|" + order.Key)
                            log(main.Length == 0 ? "🛠 Uzaktan bakım: ana bilgisayarın anahtarı ortak havuzdan bekleniyor; emir yapılmadı."
                                : $"⛔ Uzaktan bakım: ana bilgisayar olmayan birinin ({Print(order.Key)}) emri reddedildi.");
                        _refused = main + "|" + order.Key;
                        return null;
                    }
                    Trouble.WriteSafely(Path.Combine(root, SettingsFile), JsonSerializer.Serialize(now with { Key = order.Key }));
                    log($"🛠 Uzaktan bakım açıldı: ana bilgisayar tanındı ({Print(order.Key)}). Yalnız o bilgisayarın emirleri yapılır.");
                }
                else if (now.Key != order.Key)
                {
                    if (_refused != order.Key)
                        log(UI.LiveLink.Read(root).Care == order.Key
                            ? $"⛔ Uzaktan bakım: ana bilgisayarın anahtarı değişmiş ({Print(order.Key)}). Bunu sen yaptıysan bu makinede \"Anlık takip\" penceresinden uzaktan bakımı bir kez kapatıp aç."
                            : $"⛔ Uzaktan bakım: başka bir bilgisayarın ({Print(order.Key)}) emri reddedildi.");
                    _refused = order.Key;
                    return null;
                }
                return _seen.Add(ask.Id) ? ask : null; // the same one played again by somebody on the way
            }
        }
        catch (Exception ex) when (ex is JsonException or FormatException or CryptographicException or IOException or UnauthorizedAccessException) { return null; }
    }

    // ── What is done ──

    internal async Task<CareSaid?> TakeAsync(CareOrder order)
    {
        if (Open(order) is not { } ask)
            return null;
        CareSaid Said(bool ok, string text, byte[]? data = null, long size = 0) => new(ask.Id, run, name(), Environment.MachineName, ok, text, data, size);
        await _few.WaitAsync();
        try
        {
            switch (ask.Do)
            {
                case "kimler": return Said(true, BuildInfo.Version);
                case "durum": return Said(true, await StateAsync());
                case "liste": return Said(true, List(Full(ask.Path)));
                case "oku":
                {
                    string path = Full(ask.Path);
                    if (Secret(path))
                        return Said(false, "Bu dosyada şifre / anahtar var; uzaktan okunmaz.");
                    if (ask.From == 0)
                        log($"🛠 Uzaktan bakım: dosya okundu: {path}");
                    using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    file.Position = Math.Clamp(ask.From, 0, file.Length);
                    var part = new byte[Math.Min(Math.Clamp(ask.Count, 1, Part), file.Length - file.Position)];
                    int got = await file.ReadAtLeastAsync(part, part.Length, throwOnEndOfStream: false);
                    return Said(true, "", part[..got], file.Length);
                }
                case "koy":
                {
                    string coming = Coming(ask.Text);
                    Directory.CreateDirectory(Path.GetDirectoryName(coming)!);
                    using var file = new FileStream(coming, ask.From == 0 ? FileMode.Create : FileMode.Open, FileAccess.Write);
                    if (file.Length != ask.From)
                        return Said(false, "Parça sırası karıştı.");
                    file.Position = ask.From;
                    await file.WriteAsync(ask.Data ?? []);
                    return Said(true, "", null, file.Length);
                }
                case "bitir":
                {
                    // Text: the transfer, then the whole file's sum.
                    var words = ask.Text.Split('|');
                    string coming = Coming(words[0]), path = Full(ask.Path);
                    string sum;
                    using (var read = File.OpenRead(coming))
                        sum = Convert.ToHexString(await SHA256.HashDataAsync(read));
                    if (words.Length != 2 || !sum.Equals(words[1], StringComparison.OrdinalIgnoreCase))
                    {
                        File.Delete(coming);
                        return Said(false, "Dosya yolda bozuldu; yazılmadı.");
                    }
                    if (Kept(path) is { } why)
                        return Said(false, why);
                    string backup = File.Exists(path) ? Backup(path, copy: true) : "";
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.Move(coming, path, overwrite: true);
                    log($"🛠 Uzaktan bakım: dosya yazıldı: {path}");
                    return Said(true, "Yazıldı." + (backup.Length > 0 ? " Eskisi: " + backup : ""));
                }
                case "sil":
                {
                    string path = Full(ask.Path);
                    if (Kept(path) is { } why)
                        return Said(false, why);
                    if (!File.Exists(path) && !Directory.Exists(path))
                        return Said(false, "Öyle bir dosya / klasör yok.");
                    string backup = Backup(path, copy: false);
                    log($"🛠 Uzaktan bakım: silindi (yedeği {KeepBackups.TotalDays:0} gün duruyor): {path}");
                    return Said(true, "Yedeğe taşındı: " + backup);
                }
                case "tasi":
                {
                    string from = Full(ask.Path), to = Full(ask.Text);
                    if ((Kept(from) ?? Kept(to)) is { } why)
                        return Said(false, why);
                    if (File.Exists(to) || Directory.Exists(to))
                        return Said(false, "Hedefte aynı adda bir şey var.");
                    if (Directory.Exists(from))
                        Directory.Move(from, to);
                    else
                        File.Move(from, to);
                    log($"🛠 Uzaktan bakım: taşındı: {from} → {to}");
                    return Said(true, "Taşındı.");
                }
                case "klasor":
                    Directory.CreateDirectory(Full(ask.Path));
                    log($"🛠 Uzaktan bakım: klasör açıldı: {ask.Path}");
                    return Said(true, "Açıldı.");
                case "calistir":
                {
                    string shown = ask.Text.ReplaceLineEndings(" ; ");
                    log($"🛠 Uzaktan bakım: komut: {(shown.Length > 300 ? shown[..300] + "…" : shown)}");
                    var (code, text) = await CommandAsync(ask.Text, TimeSpan.FromSeconds(Math.Clamp(ask.Seconds == 0 ? 60 : ask.Seconds, 1, 1800)));
                    return Said(code == 0, text, null, code);
                }
                case "masaustu":
                {
                    log("🛠 Uzaktan bakım: masaüstünün resmi alındı.");
                    return Desktop() is { } picture ? Said(true, "", picture, picture.Length) : Said(false, "Ekran resmi alınamadı (oturum kilitli olabilir).");
                }
                case "pardus":
                    log("🛠 Uzaktan bakım: PARDUS yeniden başlatılıyor; bekçi açıp işine devam ettirecek.");
                    Background.Forget(Task.Run(async () =>
                    {
                        await Task.Delay(3000); // the answer and the log go first
                        using var me = Process.GetCurrentProcess();
                        me.Kill();
                    }), "Uzaktan yeniden başlatma");
                    return Said(true, "PARDUS 3 sn sonra kapanıyor; bekçi yeniden açacak (yarım saatte en çok 3 kez).");
                default: return Said(false, "Bilinmeyen iş: " + ask.Do);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException or System.ComponentModel.Win32Exception or ExternalException)
        {
            return Said(false, ex.Message);
        }
        finally { _few.Release(); }
    }

    /// <summary>"veri\x" is in PARDUS's data; anything else a whole path.</summary>
    internal string Full(string path)
    {
        path = Environment.ExpandEnvironmentVariables(path.Trim());
        if (path.Length == 0)
            throw new ArgumentException("Yol boş.");
        if (!Path.IsPathFullyQualified(path))
            path = Path.Combine(root, path.Equals("veri", StringComparison.OrdinalIgnoreCase) ? "" : path.StartsWith("veri\\", StringComparison.OrdinalIgnoreCase) || path.StartsWith("veri/", StringComparison.OrdinalIgnoreCase) ? path[5..] : path);
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    /// <summary>Files with a login or a key in them.</summary>
    internal static bool Secret(string path) => Path.GetFileName(path).ToLowerInvariant() is Config.AccountBook.FileName or "anlik.json" or "baglanti.json" or SettingsFile or CareDesk.KeyFile;

    /// <summary>Why this one isn't written over, moved or deleted; null: it may be. Windows would not start, or PARDUS lose everything.</summary>
    internal string? Kept(string path)
    {
        bool In(string folder) => folder.Length > 0 && (path + "\\").StartsWith(Path.TrimEndingDirectorySeparator(folder) + "\\", StringComparison.OrdinalIgnoreCase);
        bool Holds(string folder) => folder.Length > 0 && (Path.TrimEndingDirectorySeparator(folder) + "\\").StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase);
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (Path.GetPathRoot(path) is { } drive && Path.TrimEndingDirectorySeparator(drive).Equals(Path.TrimEndingDirectorySeparator(path), StringComparison.OrdinalIgnoreCase))
            return "Diskin tamamı korunuyor.";
        if (In(windows) || Holds(windows))
            return "Windows klasörü korunuyor.";
        if (new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.CommonApplicationData }.Any(f => Holds(Environment.GetFolderPath(f))))
            return "Bu klasörün tamamı korunuyor.";
        if (Holds(root))
            return "PARDUS'un veri klasörünün tamamı korunuyor.";
        if (Secret(path) || In(Path.Combine(root, BackupFolder)))
            return "Bu dosya korunuyor.";
        return null;
    }

    private string Coming(string transfer) => transfer.Length is > 0 and <= 40 && transfer.All(char.IsAsciiLetterOrDigit)
        ? Path.Combine(root, ComingFolder, transfer + ".part") : throw new ArgumentException("Aktarım adı geçersiz.");

    private string Backup(string path, bool copy)
    {
        string backups = Path.Combine(root, BackupFolder);
        Directory.CreateDirectory(backups);
        foreach (var old in new DirectoryInfo(backups).GetDirectories().Where(d => DateTime.UtcNow - d.CreationTimeUtc > KeepBackups))
            try { old.Delete(true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        string place = Path.Combine(backups, DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..4]);
        Directory.CreateDirectory(place);
        File.WriteAllText(Path.Combine(place, "nereden.txt"), path);
        string to = Path.Combine(place, Path.GetFileName(path));
        if (File.Exists(path))
        {
            if (copy)
                File.Copy(path, to);
            else
                File.Move(path, to);
        }
        else
            Directory.Move(path, to); // on another disk it fails, and nothing is lost
        return to;
    }

    private static string List(string path)
    {
        if (File.Exists(path))
            path = Path.GetDirectoryName(path)!;
        var text = new StringBuilder(path).Append('\n');
        var all = new DirectoryInfo(path).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 }).OrderBy(f => f is FileInfo).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var f in all.Take(3000))
            text.Append(CultureInfo.InvariantCulture, $"{f.LastWriteTime:yyyy-MM-dd HH:mm:ss}\t{(f is FileInfo file ? file.Length.ToString(CultureInfo.InvariantCulture) : "<klasör>")}\t{f.Name}\n");
        if (all.Count > 3000)
            text.Append(CultureInfo.InvariantCulture, $"… {all.Count - 3000} tane daha\n");
        return text.ToString();
    }

    /// <summary>A PowerShell script run to its end; past the time it and what it started are ended.</summary>
    internal static async Task<(int Code, string Text)> CommandAsync(string script, TimeSpan most)
    {
        string file = Path.Combine(Path.GetTempPath(), "pardus-" + Guid.NewGuid().ToString("N") + ".ps1");
        try
        {
            await File.WriteAllTextAsync(file, "$ProgressPreference='SilentlyContinue'\n[Console]::OutputEncoding=[Text.Encoding]::UTF8\n" + script, new UTF8Encoding(true));
            var start = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (string word in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", file })
                start.ArgumentList.Add(word);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("PowerShell açılamadı.");
            process.StandardInput.Close();
            var text = new StringBuilder();
            void Add(string? line)
            {
                lock (text)
                    if (line != null && text.Length < MostText)
                        text.Append(line).Append('\n');
            }
            process.OutputDataReceived += (_, e) => Add(e.Data);
            process.ErrorDataReceived += (_, e) => Add(e.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            using var stop = new CancellationTokenSource(most);
            int code;
            try
            {
                await process.WaitForExitAsync(stop.Token);
                code = process.ExitCode;
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                Add($"⏱ {most.TotalSeconds:0} sn içinde bitmedi; durduruldu.");
                code = -1;
            }
            lock (text)
                return (code, text.Length >= MostText ? text + "… (gerisi kesildi)" : text.ToString());
        }
        finally
        {
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private async Task<string> StateAsync()
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{Environment.MachineName} · {name()} · PARDUS {BuildInfo.Version} · {RuntimeInformation.OSDescription} · {Environment.ProcessorCount} çekirdek\n");
        text.Append(CultureInfo.InvariantCulture, $"Saat {DateTime.Now:yyyy-MM-dd HH:mm:ss} · Windows {TimeSpan.FromMilliseconds(Environment.TickCount64):d\\.hh\\:mm} açık · yönetici: {(Environment.IsPrivilegedProcess ? "evet" : "hayır")}\n");
        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (GlobalMemoryStatusEx(ref memory))
            text.Append(CultureInfo.InvariantCulture, $"RAM %{memory.Load} dolu ({memory.FreePhysical / 1048576.0:0} MB boş / {memory.TotalPhysical / 1048576.0:0}) · ayrılan bellek {(memory.TotalPage - memory.FreePage) / 1048576.0:0} / {memory.TotalPage / 1048576.0:0} MB\n");
        foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
            text.Append(CultureInfo.InvariantCulture, $"Disk {d.Name} {d.AvailableFreeSpace / 1073741824.0:0.0} GB boş / {d.TotalSize / 1073741824.0:0.0}\n");
        Dictionary<int, (string Name, double Cpu, long Memory)> Look()
        {
            var all = new Dictionary<int, (string, double, long)>();
            foreach (var p in Process.GetProcesses())
                using (p)
                    try { all[p.Id] = (p.ProcessName, p.TotalProcessorTime.TotalMilliseconds, p.PrivateMemorySize64); }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            return all;
        }
        var before = Look();
        var watch = Stopwatch.StartNew();
        await Task.Delay(1500);
        var after = Look();
        double whole = watch.Elapsed.TotalMilliseconds * Environment.ProcessorCount;
        var used = after.Select(p => (Id: p.Key, p.Value.Name, p.Value.Memory, Cpu: before.TryGetValue(p.Key, out var b) ? (p.Value.Cpu - b.Cpu) / whole * 100 : 0)).ToList();
        text.Append(CultureInfo.InvariantCulture, $"İşlemci %{used.Sum(p => p.Cpu):0} · {used.Count} program\n");
        foreach (var p in used.OrderByDescending(p => p.Cpu).Take(8).Union(used.OrderByDescending(p => p.Memory).Take(8)))
            text.Append(CultureInfo.InvariantCulture, $"  {p.Id,6}  %{p.Cpu,5:0.0}  {p.Memory / 1048576.0,6:0} MB  {p.Name}\n");
        return text.ToString();
    }

    private static byte[]? Desktop()
    {
        var all = SystemInformation.VirtualScreen;
        using var picture = new Bitmap(all.Width, all.Height);
        using (var g = Graphics.FromImage(picture))
            g.CopyFromScreen(all.Location, Point.Empty, all.Size);
        return UI.ScreenAsk.Jpeg(picture, 1920);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhysical, FreePhysical, TotalPage, FreePage, TotalVirtual, FreeVirtual, FreeExtended;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
