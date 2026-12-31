using System.Text.Json;
using System.Text.Json.Serialization;
using SekoBot.Config;

namespace SekoBot.Pool;

/// <summary>Which pool this computer is in: the private GitHub repository and the key (kept encrypted for this Windows user).</summary>
internal sealed class PoolLink
{
    public string Repo { get; set; } = "";
    public string Key { get; set; } = "";

    public bool Set => GitHubPool.LooksRight(Repo) && Secret.Unprotect(Key).Length > 0;

    /// <summary>A pool and a key are saved, but this Windows can't open the key (Windows installed anew, the folder from
    /// another computer or user): not "off", the user has to write the key again.</summary>
    [JsonIgnore] public bool KeyLost => GitHubPool.LooksRight(Repo) && Key.Length > 0 && Secret.Unprotect(Key).Length == 0;
}

/// <summary>
/// The pool kept up on this computer: a round every minute (one PARDUS per computer: the one that holds the pool's lock),
/// what came told (the settings put in at once), what went wrong told once.
/// </summary>
internal static class PoolService
{
    private static readonly object Gate = new();
    private static FileStream? _held;
    private static PoolSync? _sync;
    private static string _syncFor = "";
    private static readonly SemaphoreSlim Busy = new(1, 1);
    private static string? _lastError;
    /// <summary>Rounds gone wrong in a row: one alone isn't told (GitHub now and then says "bad key" and takes it a minute later).</summary>
    private static int _failed;
    private static bool _lostTold;

    public const string KeyLostText = "Kayıtlı anahtar bu Windows'ta açılamıyor (Windows yeniden kurulmuş olabilir). Anahtarı yeniden yazıp \"Bağlan\"a bas.";

    public static string Folder => Path.Combine(ProfileStore.Directory, "havuz");
    private static string LinkFile => Path.Combine(Folder, "baglanti.json");

    /// <summary>Files the pool brought (pool paths).</summary>
    public static event Action<IReadOnlyList<string>>? Came;
    /// <summary>A line for the log.</summary>
    public static event Action<string>? Said;
    /// <summary>The saved key can't be opened (told once, by the one PARDUS that keeps the pool): the user has to do something.</summary>
    public static event Action<string>? Lost;

    /// <summary>How it went last, for the settings page.</summary>
    public static string Status { get; private set; } = "";

    public static PoolLink Link()
    {
        try
        {
            if (File.Exists(LinkFile))
                return JsonSerializer.Deserialize<PoolLink>(File.ReadAllText(LinkFile)) ?? new PoolLink();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return new PoolLink();
    }

    /// <summary>The pool set (an empty repository name: off). Another repository than before: joined anew.</summary>
    public static void SetLink(string repo, string key)
    {
        lock (Gate)
        {
            var old = Link();
            var link = new PoolLink { Repo = GitHubPool.Clean(repo), Key = key.Length > 0 ? Secret.Protect(key.Trim()) : old.Key };
            Directory.CreateDirectory(Folder);
            Trouble.WriteSafely(LinkFile, JsonSerializer.Serialize(link));
            if (!string.Equals(old.Repo, link.Repo, StringComparison.OrdinalIgnoreCase))
            {
                new PoolSync(ProfileStore.Directory, new GitHubPool(link.Repo, "")).Forget();
                SharedSettings.On = false;
                _sync = null;
            }
            _lastError = null;
            _lostTold = false;
            Status = link.KeyLost ? KeyLostText : link.Set ? "Bağlanıyor…" : "Kapalı";
        }
    }

    /// <summary>This PARDUS keeps the pool when no other on the computer does.</summary>
    private static bool Mine()
    {
        if (_held != null)
            return true;
        try
        {
            Directory.CreateDirectory(Folder);
            _held = new FileStream(Path.Combine(Folder, "sira.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException) { return false; }
    }

    /// <summary>On when this computer has been with the pool before (its settings are shared from the start).</summary>
    public static void Start()
    {
        var link = Link();
        if (!link.Set)
            return;
        var sync = SyncFor(link);
        SharedSettings.On = sync.Joined;
    }

    private static PoolSync SyncFor(PoolLink link)
    {
        lock (Gate)
        {
            string key = link.Repo + "|" + link.Key;
            if (_sync == null || _syncFor != key)
            {
                _sync = new PoolSync(ProfileStore.Directory, new GitHubPool(link.Repo, Secret.Unprotect(link.Key)));
                _syncFor = key;
            }
            return _sync;
        }
    }

    /// <summary>One round now (the minute's timer, or "Bağlan" on the settings page). True when it went well.</summary>
    public static async Task<bool> RoundAsync(bool byUser = false)
    {
        var link = Link();
        if (link.KeyLost)
        {
            Status = KeyLostText;
            if (!_lostTold && Mine())
            {
                _lostTold = true;
                Lost?.Invoke("⚠ Ortak havuz çalışmıyor: " + KeyLostText + " (Sistem sayfası, Ortak havuz). O zamana kadar pazar, harita ve ayarlar bu bilgisayarla paylaşılmaz.");
            }
            return false;
        }
        if (!link.Set)
        {
            Status = "Kapalı";
            return false;
        }
        if (!Mine())
        {
            // Another PARDUS on this computer keeps it: the settings it brings are read from the shared file.
            SharedSettings.On = true;
            Status = "Bu bilgisayardaki diğer PARDUS eşitliyor";
            return true;
        }
        if (!await Busy.WaitAsync(0))
            return false;
        try
        {
            var sync = SyncFor(link);
            var round = await sync.RoundAsync();
            bool first = !SharedSettings.On;
            SharedSettings.On = true;
            Status = $"Bağlı ✓ · son eşitleme {DateTime.Now:HH:mm}" +
                     (round.Came.Count + round.Went.Count > 0 ? $" ({round.Came.Count} dosya geldi, {round.Went.Count} gitti)" : "");
            if (_lastError != null || byUser || first)
                Said?.Invoke(first ? "🔄 Ortak havuza bağlanıldı: pazar, harita, eşya bilgileri ve genel ayarlar artık ortak."
                                   : "🔄 Ortak havuz: " + Status);
            _lastError = null;
            _failed = 0;
            if (round.Came.Count > 0 || first)
                Came?.Invoke(round.Came);
            return true;
        }
        catch (PoolException ex)
        {
            Status = "Bağlanamadı: " + ex.Message;
            if (++_failed >= 2 && _lastError != ex.Message || byUser)
            {
                Said?.Invoke("⚠ Ortak havuza bağlanılamadı: " + ex.Message);
                _lastError = ex.Message;
            }
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException)
        {
            Status = "Bağlanamadı: " + ex.Message;
            if (_lastError != ex.Message || byUser)
                Said?.Invoke("⚠ Ortak havuz eşitlenemedi: " + ex.Message);
            _lastError = ex.Message;
            return false;
        }
        finally { Busy.Release(); }
    }
}
