using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>What one bot shows on top of its column in "Tüm günlükler" (written beside its log every few seconds).</summary>
internal sealed record BotCard(string Name, int Level, string Now, Tone Tone, bool Running, double? Hp, double? Mp,
    int? BagFree, int? HpPotions, int? MpPotions, int Kills, long Exp, long Yang, int Deaths, string Run, string Alert = "");

/// <summary>
/// Every bot's log in one folder (the user 2026-12-19: "tüm botları ve günlüklerini aynı anda görebilmenin bir yolu var
/// mı?"; five bots, each in its own VMware machine): the machine's PARDUS writes its log and its state also to the folder
/// the computer shares with it (VMware's Shared Folders, named <see cref="ShareName"/>; found by itself, nothing to set),
/// and <see cref="AllLogsForm"/> on the computer shows them side by side. Only logs go there: no settings, no keys.
/// Written on a thread of its own: a slow share never holds the bot or the window.
/// </summary>
internal static class AllLogs
{
    public const string ShareName = "PARDUS-gunluk", LogEnd = ".gunluk.txt", OldEnd = ".gunluk-eski.txt", StatusEnd = ".durum.json";
    private const string Share = @"\\vmware-host\Shared Folders\" + ShareName;
    internal const long MaxBytes = 2 * 1024 * 1024;
    private const int MostWaiting = 2000;

    /// <summary>The folder on the computer whose window shows them all (made when that window is first opened).</summary>
    public static string HostFolder => Path.Combine(ProfileStore.Directory, "tum-gunlukler");

    private static readonly object Gate = new();
    private static readonly Queue<string> Waiting = new();
    private static string _name = "", _writtenName = "";
    private static BotCard? _card;
    private static bool _started;

    public static void Line(string line)
    {
        lock (Gate)
        {
            Waiting.Enqueue(line);
            while (Waiting.Count > MostWaiting)
                Waiting.Dequeue();
        }
    }

    /// <summary>The bot's state now (its name is the file's name: two machines copied from one have the same computer name).</summary>
    public static void Show(BotCard card)
    {
        lock (Gate)
        {
            _card = card;
            if (card.Name.Trim().Length > 0)
                _name = card.Name.Trim();
        }
    }

    public static void Start()
    {
        if (_started)
            return;
        _started = true;
        new Thread(Loop) { IsBackground = true, Name = "Tüm günlükler", Priority = ThreadPriority.BelowNormal }.Start();
    }

    private static void Loop()
    {
        string? folder = null;
        DateTime lookAt = DateTime.MinValue, cardAt = DateTime.MinValue;
        bool told = false;
        while (true)
        {
            Thread.Sleep(1000);
            try
            {
                if (folder == null)
                {
                    if (DateTime.UtcNow < lookAt)
                        continue;
                    lookAt = DateTime.UtcNow.AddSeconds(30);
                    folder = Find();
                    if (folder == null)
                        continue;
                    if (!told)
                        LogFile.Append($"[{DateTime.Now:HH:mm:ss}] 📋 Günlük ortak klasöre de yazılıyor (\"Tüm günlükler\" penceresi için).{Environment.NewLine}");
                    told = true;
                }
                bool card = DateTime.UtcNow - cardAt >= TimeSpan.FromSeconds(3);
                Write(folder, card);
                if (card)
                    cardAt = DateTime.UtcNow;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                folder = null; // the share gone (the machine's setting turned off): looked for again in a while
            }
            catch (Exception ex)
            {
                Background.Quiet("Ortak günlük", ex);
                folder = null;
            }
        }
    }

    /// <summary>The shared folder in a VMware machine, else this computer's own (only once its window was opened).</summary>
    private static string? Find() =>
        InVmware() && Directory.Exists(Share) ? Share : Directory.Exists(HostFolder) ? HostFolder : null;

    // Looked up only there: on an ordinary computer asking for "vmware-host" goes out to the network for nothing.
    private static bool InVmware()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\VMware, Inc.\VMware Tools");
        return key != null;
    }

    /// <summary>The waiting lines (and the state) written; a line that couldn't be written stays waiting.</summary>
    internal static void Write(string folder, bool withCard)
    {
        string[] lines;
        string name;
        BotCard? card;
        lock (Gate)
        {
            if (_name.Length == 0)
                return; // not in the game yet: whose log isn't known
            (lines, name, card) = ([.. Waiting], SafeName(_name), _card);
        }
        if (_writtenName.Length > 0 && _writtenName != name)
            File.Delete(Path.Combine(folder, _writtenName + StatusEnd)); // another character now: the old one's column goes
        _writtenName = name;
        if (lines.Length > 0)
        {
            string path = Path.Combine(folder, name + LogEnd);
            var file = new FileInfo(path);
            if (file.Exists && file.Length > MaxBytes)
                LogFile.Turn(path, Path.Combine(folder, name + OldEnd));
            File.AppendAllText(path, string.Concat(lines));
            lock (Gate)
                for (int i = 0; i < lines.Length && Waiting.Count > 0 && ReferenceEquals(Waiting.Peek(), lines[i]); i++)
                    Waiting.Dequeue();
        }
        if (withCard && card != null)
            File.WriteAllText(Path.Combine(folder, name + StatusEnd), JsonSerializer.Serialize(card with { Name = card.Name.Length > 0 ? card.Name : name }));
    }

    internal static string SafeName(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    /// <summary>For the tests: nothing waiting, nobody known.</summary>
    internal static void Forget()
    {
        lock (Gate)
        {
            Waiting.Clear();
            (_name, _writtenName, _card) = ("", "", null);
        }
    }
}

/// <summary>One bot's files read for its column: its state, and the lines new since the last look.</summary>
internal sealed class BotLogReader(string folder, string key)
{
    private const int FirstTail = 64 * 1024, MostAtOnce = 512 * 1024;
    private long _at = -1;

    public string Key => key;
    public BotCard? Card { get; private set; }
    /// <summary>When the bot last wrote its state (this computer's clock: the machines' clocks may differ).</summary>
    public DateTime SeenUtc { get; private set; }

    /// <summary>The bots with a state written within <paramref name="within"/>, by name.</summary>
    public static List<string> Keys(string folder, TimeSpan within) =>
        !Directory.Exists(folder) ? [] : [.. new DirectoryInfo(folder).GetFiles("*" + AllLogs.StatusEnd)
            .Where(f => DateTime.UtcNow - f.LastWriteTimeUtc < within).Select(f => f.Name[..^AllLogs.StatusEnd.Length]).Order(StringComparer.CurrentCultureIgnoreCase)];

    public List<string> Read()
    {
        try
        {
            var state = new FileInfo(Path.Combine(folder, key + AllLogs.StatusEnd));
            if (state.Exists && state.LastWriteTimeUtc != SeenUtc)
            {
                using var s = new FileStream(state.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (s.Length is > 0 and < 16 * 1024 && JsonSerializer.Deserialize<BotCard>(s) is { } card)
                    (Card, SeenUtc) = (card, state.LastWriteTimeUtc);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { } // being written: next time
        try
        {
            string path = Path.Combine(folder, key + AllLogs.LogEnd);
            if (!File.Exists(path))
                return [];
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            bool cut = false;
            if (_at < 0 || f.Length < _at || f.Length - _at > MostAtOnce)
            {
                // The first look (or a new file after the old one filled up): only its end.
                cut = f.Length > FirstTail;
                _at = cut ? f.Length - FirstTail : 0;
            }
            if (f.Length == _at)
                return [];
            f.Position = _at;
            var bytes = new byte[f.Length - _at];
            int n = f.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
            // Up to the last whole line: a letter or a line half written waits for the next look.
            int end = Array.LastIndexOf(bytes, (byte)'\n', Math.Max(0, n - 1)) + 1;
            if (n == 0 || end == 0)
                return [];
            _at += end;
            var lines = Encoding.UTF8.GetString(bytes, 0, end).Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
            return cut && lines.Count > 0 ? lines[1..] : lines;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }
}
