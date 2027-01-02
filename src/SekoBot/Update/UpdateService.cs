using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SekoBot.Update;

internal sealed record PreparedUpdate(string Version, string FilePath, string? TelegramChat = null);
internal sealed record UpdateCheckResult(PreparedUpdate? Update, string? Error);

/// <summary>
/// Silent auto-update from the project-owned GitHub preview release.
/// Downloads to a sibling temporary file and verifies SHA-256 before replacing anything.
/// </summary>
internal static class UpdateService
{
    private const string ManifestUrl =
        "https://github.com/SerkanAydin06/SekoBot/releases/download/preview/SekoBot.manifest.json";
    private const string ExecutableUrl =
        "https://github.com/SerkanAydin06/SekoBot/releases/download/preview/SekoBot.exe";

    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(KnownAddresses.Handler()) { Timeout = DownloadMost };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SekoBot", "0.4"));
        // Never get a cached manifest that still names the previous build.
        client.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
        return client;
    }

    /// <summary>
    /// The new exe (~60 MB) downloaded within this. It was 90 s: on a slower line (the laptop, 2026-12-18) every try ran
    /// out ("zaman aşımına uğradı" each 15 min) and an update came in 25 minutes late.
    /// </summary>
    internal static TimeSpan DownloadMost => TimeSpan.FromMinutes(10); // a property: a field here would still be zero when Client above is made (start-up crash, 2026-12-18)

    private sealed class UpdateManifest
    {
        public string? Commit { get; set; }
        public string? Version { get; set; }
        public string? Sha256 { get; set; }
        public long Length { get; set; }
    }

    /// <summary>
    /// This SekoBot's own exe: where it was started from, else the same file name in its folder as the program sees it
    /// now (seen: "çalışan dosya bulunamadı" right after the folder was renamed while SekoBot ran).
    /// </summary>
    private static string? RunningFile()
    {
        string? path = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            return path;
        try
        {
            using var self = System.Diagnostics.Process.GetCurrentProcess();
            if (self.MainModule?.FileName is { } module && File.Exists(module))
                return module;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        string name = Path.GetFileName(path ?? "SekoBot.exe");
        string inBase = Path.Combine(AppContext.BaseDirectory, name.Length > 0 ? name : "SekoBot.exe");
        return File.Exists(inBase) ? inBase : path;
    }

    internal static string DownloadPath(string executable) =>
        Path.Combine(Path.GetDirectoryName(executable)!, $".SekoBot.update-{Guid.NewGuid():N}.exe");

    internal static UpdateCheckResult Interrupted(bool cancelled) => new(null, cancelled
        ? "Güncelleme denetimi iptal edildi."
        : "Güncelleme zaman aşımına uğradı; kurulu sürümün güncelliği doğrulanamadı.");

    /// <summary>
    /// Only the release's manifest read (no download): the newer version's name when the release is another build than
    /// this one, null when this one is current (or a developer build). Error: why it couldn't be told.
    /// </summary>
    public static async Task<(string? Version, string? Error)> NewerVersionAsync(CancellationToken token = default)
    {
        if (BuildInfo.Commit.Length != 40)
            return (null, null);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            using var response = await Client.GetAsync(ManifestUrl, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            if (!response.IsSuccessStatusCode)
                return (null, $"Güncelleme bilgisi okunamadı (HTTP {(int)response.StatusCode}).");
            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
            var manifest = await JsonSerializer.DeserializeAsync<UpdateManifest>(
                stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }, deadline.Token);
            if (manifest == null || string.IsNullOrWhiteSpace(manifest.Commit))
                return (null, "Güncelleme bildirimi geçersiz.");
            return string.Equals(BuildInfo.Commit, manifest.Commit, StringComparison.OrdinalIgnoreCase)
                ? (null, null) : (manifest.Version ?? manifest.Commit[..Math.Min(7, manifest.Commit.Length)], null);
        }
        catch (OperationCanceledException)
        {
            return (null, Interrupted(token.IsCancellationRequested).Error);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException)
        {
            return (null, "Güncelleme denetimi başarısız: " + ex.Message);
        }
    }

    public static async Task<UpdateCheckResult> CheckAndDownloadAsync(
        CancellationToken token = default)
    {
        // Only published release builds auto-update. Developers never overwrite build output.
        if (BuildInfo.Commit.Length != 40)
            return new UpdateCheckResult(null, null);

        string? executable = RunningFile();
        // Any file name works ("SekoBot (1).exe" from a browser download included).
        if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable))
            return new UpdateCheckResult(null, "Otomatik güncelleme: PARDUS'un kendi dosyası bulunamadı (klasörü taşınmış ya da " +
                                               "adı değişmiş olabilir). PARDUS'u kapatıp yeniden açınca güncellenir.");

        string tempFile = DownloadPath(executable);
        bool prepared = false;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(DownloadMost);
        var downloadToken = deadline.Token;
        try
        {
            using var manifestResponse = await Client.GetAsync(
                ManifestUrl, HttpCompletionOption.ResponseHeadersRead, downloadToken);
            if (!manifestResponse.IsSuccessStatusCode)
                return new UpdateCheckResult(null,
                    $"Güncelleme bilgisi okunamadı (HTTP {(int)manifestResponse.StatusCode}).");

            await using var manifestStream = await manifestResponse.Content.ReadAsStreamAsync(downloadToken);
            var manifest = await JsonSerializer.DeserializeAsync<UpdateManifest>(
                manifestStream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }, downloadToken);

            if (manifest == null || string.IsNullOrWhiteSpace(manifest.Commit) ||
                string.IsNullOrWhiteSpace(manifest.Sha256) ||
                manifest.Sha256.Length != 64 || !manifest.Sha256.All(Uri.IsHexDigit) ||
                manifest.Length < 200_000 || manifest.Length > 400_000_000)
                return new UpdateCheckResult(null, "Güncelleme bildirimi geçersiz.");

            if (string.Equals(BuildInfo.Commit, manifest.Commit, StringComparison.OrdinalIgnoreCase))
                return new UpdateCheckResult(null, null);

            using var response = await Client.GetAsync(
                ExecutableUrl, HttpCompletionOption.ResponseHeadersRead, downloadToken);
            response.EnsureSuccessStatusCode();

            await using (var input = await response.Content.ReadAsStreamAsync(downloadToken))
            await using (var output = new FileStream(tempFile, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 131_072, FileOptions.Asynchronous))
            {
                await input.CopyToAsync(output, downloadToken);
            }

            var downloaded = new FileInfo(tempFile);
            if (downloaded.Length != manifest.Length)
                throw new InvalidDataException("Güncellemenin dosya boyutu doğrulanamadı.");

            await using var checkFile = new FileStream(tempFile, FileMode.Open, FileAccess.Read,
                FileShare.Read, 131_072, FileOptions.Asynchronous);
            byte[] hash = await SHA256.HashDataAsync(checkFile, downloadToken);
            if (!CryptographicOperations.FixedTimeEquals(
                hash, Convert.FromHexString(manifest.Sha256)))
                throw new InvalidDataException("Güncellemenin SHA-256 değeri doğrulanamadı.");

            prepared = true;
            return new UpdateCheckResult(new PreparedUpdate(manifest.Version ?? manifest.Commit[..7], tempFile), null);
        }
        catch (OperationCanceledException)
        {
            return Interrupted(token.IsCancellationRequested);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(null, "Otomatik güncelleme başarısız: " + ex.Message);
        }
        finally
        {
            if (!prepared)
                try { File.Delete(tempFile); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// cmd started on the script. All of it in one more pair of quotes (/S takes just those off): a list of arguments leaves cmd
    /// to take the script's own quotes off, and with a space in the temp folder's path ("C:\Users\Ali Can\…") it ran nothing:
    /// PARDUS closed for the update and never came back.
    /// </summary>
    internal static ProcessStartInfo Installer(string script, string executable, string replacement, int pid) => new()
    {
        FileName = "cmd.exe",
        Arguments = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"/D /S /C \"\"{script}\" \"{executable}\" \"{replacement}\" {pid}\""),
        UseShellExecute = false,
        CreateNoWindow = true,
        WorkingDirectory = Path.GetDirectoryName(executable)!,
    };

    /// <summary>
    /// An EXE cannot reliably replace itself while running. Launch Windows cmd
    /// to wait until this process (by PID) has exited, swap verified files, and restart.
    /// </summary>
    public static void InstallAfterExit(PreparedUpdate update)
    {
        string executable = RunningFile()
            ?? throw new InvalidOperationException("Çalıştırılabilir dosya bulunamadı.");
        if (!File.Exists(update.FilePath))
            throw new FileNotFoundException("Doğrulanmış güncelleme dosyası kayboldu.", update.FilePath);

        string updaterFile = Path.Combine(Path.GetTempPath(),
            "SekoBot-updater-" + Guid.NewGuid().ToString("N") + ".cmd");

        const string script = """
@echo off
setlocal DisableDelayedExpansion
set "target=%~1"
set "replacement=%~2"
set "old=%~1.old"
set "pid=%~3"
rem Wait (max ~30 s) until the old SekoBot has really exited: a running EXE can be renamed,
rem so without this the new one could start while the old one still owns the F10/F11 hotkeys.
for /L %%I in (1,1,30) do (
  tasklist /FI "PID eq %pid%" /NH 2>NUL | find " %pid% " >NUL || goto swap
  ping -n 2 127.0.0.1 >NUL
)
:swap
for /L %%I in (1,1,60) do (
  ping -n 2 127.0.0.1 >NUL
  call :replace 9>>"%target%.update.lock" 2>NUL
  if not errorlevel 1 goto launch
)
rem Not replaced (the file held): the old PARDUS started again, else none ran after it closed for the update.
if exist "%target%" start "" "%target%"
exit /B 1

:replace
if not exist "%replacement%" exit /B 1
rem No byte-by-byte check whether the two are the same: on two 59 MB files it took 130 s, the game standing
rem idle meanwhile (the file was checked when it came in; the same one put in place again does no harm).
if exist "%target%" (
  move /Y "%target%" "%old%" >NUL 2>&1 || exit /B 1
)
move /Y "%replacement%" "%target%" >NUL 2>&1 && exit /B 0
if exist "%old%" move /Y "%old%" "%target%" >NUL 2>&1
exit /B 1

:launch
rem Nothing left over beside PARDUS (the user: only what is needed in its folder).
del /F /Q "%old%" >NUL 2>&1
del /F /Q "%target%.update.lock" >NUL 2>&1
start "" "%target%"
exit /B 0
""";

        File.WriteAllText(updaterFile, script, new UTF8Encoding(false));
        var launch = Installer(updaterFile, executable, update.FilePath, Environment.ProcessId);
        if (update.TelegramChat is { } chat)
        {
            launch.Environment["SEKOBOT_UPDATED_CHAT"] = chat;
            launch.Environment["SEKOBOT_UPDATED_VERSION"] = update.Version;
        }

        using var updater = Process.Start(launch)
            ?? throw new InvalidOperationException("Windows güncelleme işlemi başlatılamadı.");
        UI.LiveTunnel.Stay = true; // the new PARDUS goes on with it
    }
}
