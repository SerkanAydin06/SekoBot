using System.Text;
using System.Text.Json;
using SekoBot.Bot;
using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>What one bot shows on top of its column in "Tüm günlükler" (written beside its log every few seconds).</summary>
internal sealed record BotCard(string Name, int Level, string Now, Tone Tone, bool Running, double? Hp, double? Mp,
    int? BagFree, int? HpPotions, int? MpPotions, int Kills, long Exp, long Yang, int Deaths, string Run, string Alert = "",
    string Ip = "", string Machine = "", string Mode = "", string Via = "",
    long? Money = null, BagLot[]? Bag = null, DeathNote? Death = null, double[]? Use = null, int? Potions = null, PlaceNote? Place = null, DayGot? Got = null,
    long? LevelExp = null, long? LevelLeft = null, int? Ping = null, string Vpn = "", LinkStep[]? Link = null, string Points = "", ShopNote? Shops = null, int? Bonus = null, string[]? Cards = null);

/// <summary>
/// Every bot's log in one folder (the user 2026-12-19: "tüm botları ve günlüklerini aynı anda görebilmenin bir yolu var
/// mı?"; five bots, each in its own VMware machine): the machine's PARDUS sends its log and its state to the computer's
/// over VMware's own network (<see cref="AllLogsNet"/>; nothing to set in the machine), and <see cref="AllLogsForm"/> on the
/// computer shows them side by side. Only logs go there: no settings, no keys. Sent on a thread of its own: a slow or
/// missing computer never holds the bot or the window.
/// </summary>
internal static partial class AllLogs
{
    public const string LogEnd = ".gunluk.txt", OldEnd = ".gunluk-eski.txt", StatusEnd = ".durum.json";
    internal const long MaxBytes = 2 * 1024 * 1024;
    private const int MostWaiting = 2000, MostLetters = 500_000;

    /// <summary>The folder on the computer whose window shows them all (made when that window is first opened).</summary>
    public static string HostFolder => Path.Combine(ProfileStore.Directory, "tum-gunlukler");

    private static readonly object Gate = new(), Files = new();
    private static readonly Queue<string> Waiting = new(), Pooled = new(), Live = new();
    /// <summary>When a line to the computer last took something (the bot's log reached it).</summary>
    private static DateTime _reachedUtc = DateTime.UtcNow;
    internal static readonly TimeSpan CutAfter = TimeSpan.FromSeconds(90);
    private static string _name = "", _sentName = "";
    private static BotCard? _card;
    private static bool _started;
    private static int _listening;

    public static void Line(string line)
    {
        lock (Gate)
        {
            Waiting.Enqueue(line);
            while (Waiting.Count > MostWaiting)
                Waiting.Dequeue();
            Live.Enqueue(line);
            while (Live.Count > MostWaiting)
                Live.Dequeue();
            // Through the pool only what tells something (the 🔬 pick-up lines are half the log).
            if (!line.Contains("🔬", StringComparison.Ordinal))
            {
                Pooled.Enqueue(line);
                while (Pooled.Count > MachineNotes.Lines)
                    Pooled.Dequeue();
            }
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

    private static DateTime _bagSentUtc, _bagLiveUtc;

    /// <summary>The state as it is sent every few seconds: with the bag in it only once a minute.</summary>
    private static BotCard? Light(ref DateTime bagAt)
    {
        if (_card is not { } all || all.Bag == null && all.Got == null)
            return _card;
        if (DateTime.UtcNow - bagAt < TimeSpan.FromMinutes(1))
            return _card with { Bag = null, Got = null };
        bagAt = DateTime.UtcNow;
        return _card;
    }

    /// <summary>The log hasn't reached the computer for a while (no line to it: a VPN, the computer's PARDUS closed).</summary>
    public static bool CutOff(DateTime nowUtc) => nowUtc - _reachedUtc > CutAfter;

    /// <summary>The lines waiting for the computer dropped: they went through the pool.</summary>
    public static void DropWaiting()
    {
        lock (Gate)
            Waiting.Clear();
    }

    private static string _liveName = "";

    /// <summary>What waits for the message server (<see cref="LiveLine"/>), with the state when asked; null: nothing.</summary>
    internal static BotNews? LiveNews(bool withCard, int mostLetters)
    {
        lock (Gate)
        {
            if (_name.Length == 0)
                return null;
            var lines = new List<string>();
            int letters = 0;
            foreach (string line in Live)
            {
                if (lines.Count > 0 && (letters += line.Length) > mostLetters)
                    break;
                lines.Add(line);
            }
            var card = withCard ? Light(ref _bagLiveUtc) : null;
            return lines.Count == 0 && card == null ? null
                : new BotNews(_name, [.. lines], card, _liveName.Length > 0 && _liveName != _name ? _liveName : "");
        }
    }

    /// <summary>A computer has them. While the local network doesn't reach it, what waited for that one goes too (else twice later).</summary>
    internal static void LiveTaken(BotNews news)
    {
        lock (Gate)
        {
            _liveName = news.Name;
            for (int i = 0; i < news.Lines.Length && Live.Count > 0 && ReferenceEquals(Live.Peek(), news.Lines[i]); i++)
                Live.Dequeue();
            if (CutOff(DateTime.UtcNow))
                Waiting.Clear();
        }
    }

    /// <summary>The last lines kept for the pool (not the pick-up details). They stay: a note written over before the pool
    /// took it loses nothing, the next one has them too (the computer adds only the new ones).</summary>
    public static string[] LastPooled()
    {
        lock (Gate)
            return [.. Pooled];
    }

    /// <summary>The last line in a bot's log on this computer (in the file before it, just turned); null: none.</summary>
    internal static string? LastSaved(string folder, string name)
    {
        lock (Files)
            foreach (string end in new[] { LogEnd, OldEnd })
            {
                string path = Path.Combine(folder, name + end);
                if (!File.Exists(path))
                    continue;
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                file.Seek(-Math.Min(file.Length, 8 * 1024), SeekOrigin.End);
                using var reader = new StreamReader(file);
                if (reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).LastOrDefault(MachineNotes.Dated) is { } line)
                    return line;
            }
        return null;
    }

    /// <summary>This PARDUS takes the machines' logs ("Tüm günlükler" opened here once).</summary>
    public static bool Listening => Volatile.Read(ref _listening) == 1;

    public static BotCard? CardNow()
    {
        lock (Gate)
            return _card is { } c && _name.Length > 0 ? c with { Name = _name } : _card;
    }

    public static void Start()
    {
        if (_started)
            return;
        _started = true;
        if (Directory.Exists(HostFolder))
            Listen(); // its window was opened here before: the logs are kept also while it is closed
        LiveLine.Start();
        new Thread(Loop) { IsBackground = true, Name = "Tüm günlükler", Priority = ThreadPriority.BelowNormal }.Start();
    }

    /// <summary>On the computer: the machines' logs taken from now on.</summary>
    public static void Listen()
    {
        if (Interlocked.Exchange(ref _listening, 1) == 0)
            Background.Forget(Task.Run(() => AllLogsNet.ListenAsync(HostFolder)), "Tüm günlükler (dinleme)");
    }

    private static void Loop()
    {
        AllLogsNet.Line? line = null;
        DateTime lookAt = DateTime.MinValue, cardAt = DateTime.MinValue;
        bool told = false, asked = false;
        while (true)
        {
            Thread.Sleep(1000);
            try
            {
                bool card = DateTime.UtcNow - cardAt >= TimeSpan.FromSeconds(3);
                if (line == null && DateTime.UtcNow >= lookAt)
                {
                    lookAt = DateTime.UtcNow.AddSeconds(15);
                    if (AllLogsNet.ComputerSeenFromHere() is { } computer)
                    {
                        line = new AllLogsNet.Line(computer);
                        asked = false;
                        if (!told)
                            LogFile.Append($"[{DateTime.Now:HH:mm:ss}] 📋 Günlük ana bilgisayardaki \"Tüm günlükler\" penceresine de gönderiliyor.{Environment.NewLine}");
                        told = true;
                    }
                }
                if (line != null)
                {
                    if (!asked)
                        asked = FillGap(line);
                    Send(line.Send, card);
                    _reachedUtc = DateTime.UtcNow;
                    if (line.ScreenWanted)
                        SendScreen(line.Send);
                    else
                        SendVideo(line);
                }
                else if (Directory.Exists(HostFolder))
                {
                    Send(news => Save(HostFolder, news), card);
                    // The bot plays on the computer itself: its picture straight into the folder.
                    if (CardNow() is { Name.Length: > 0 } mine && ScreenAsk.Wanted(HostFolder, mine.Name))
                        SendScreen(news => ScreenAsk.Save(ScreenAsk.LocalShot(HostFolder, mine.Name), news.Screen));
                }
                if (card)
                    cardAt = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                if (ex is not (IOException or UnauthorizedAccessException or System.Net.Sockets.SocketException))
                    Background.Quiet("Ortak günlük", ex);
                VideoPost.Again();
                line?.Dispose(); // the computer off or its PARDUS closed: tried again in a while
                line = null;
            }
        }
    }

    /// <summary>Somebody looks at this bot's screen: a picture of the game now.</summary>
    private static void SendScreen(Action<BotNews> to)
    {
        string name;
        lock (Gate)
            name = _name;
        if (name.Length > 0 && ScreenAsk.Camera?.Invoke(ScreenAsk.LocalSide) is { } picture)
            to(new BotNews(name, [], null, Shows: true, Screen: picture));
    }

    private static DateTime _videoAt;

    /// <summary>A few pieces of the next video to the computer; one that doesn't take videos yet (an older PARDUS) is asked again in a while.</summary>
    private static void SendVideo(AllLogsNet.Line line)
    {
        string name;
        lock (Gate)
            name = _name;
        if (name.Length == 0 || DateTime.UtcNow < _videoAt)
            return;
        for (int i = 0; i < 3 && VideoPost.Next(Bot.PlayerVideos.Folder) is { } piece; i++)
            if (line.SendAll(new BotNews(name, [], null, "", piece)))
                VideoPost.Taken(piece);
            else
            {
                VideoPost.Again();
                _videoAt = DateTime.UtcNow.AddMinutes(5);
                return;
            }
    }

    /// <summary>The waiting lines (and the state) given to <paramref name="to"/>; what it couldn't take stays waiting.</summary>
    internal static void Send(Action<BotNews> to, bool withCard)
    {
        var lines = new List<string>();
        string name;
        BotCard? card;
        lock (Gate)
        {
            if (_name.Length == 0)
                return; // not in the game yet: whose log isn't known
            int letters = 0;
            foreach (string line in Waiting)
            {
                if (lines.Count > 0 && (letters += line.Length) > MostLetters)
                    break;
                lines.Add(line);
            }
            (name, card) = (_name, withCard ? Light(ref _bagSentUtc) : null);
        }
        if (lines.Count == 0 && card == null)
            return;
        to(new BotNews(name, [.. lines], card, _sentName.Length > 0 && _sentName != name ? _sentName : "", Shows: true));
        _sentName = name;
        lock (Gate)
            for (int i = 0; i < lines.Count && Waiting.Count > 0 && ReferenceEquals(Waiting.Peek(), lines[i]); i++)
                Waiting.Dequeue();
    }

    /// <summary>A bot's news written into the folder the window reads.</summary>
    internal static void Save(string folder, BotNews news)
    {
        lock (Files)
        {
            string name = SafeName(news.Name);
            if (!string.IsNullOrEmpty(news.Before) && news.Before != name)
                File.Delete(Path.Combine(folder, SafeName(news.Before) + StatusEnd)); // another character now: the old one's column goes
            if (news.Lines.Length > 0)
            {
                LinkBook.Took(folder, name, null, "", news.Lines, DateTime.Now); // before the lines are in the log it is first read out of
                PlayerBook.Took(folder, name, news.Lines);
                EventBook.Took(folder, name, news.Lines);
                BuyBook.Took(folder, name, news.Lines);
                string path = Path.Combine(folder, name + LogEnd);
                var file = new FileInfo(path);
                if (file.Exists && file.Length > MaxBytes)
                    LogFile.Turn(path, Path.Combine(folder, name + OldEnd));
                File.AppendAllText(path, string.Concat(news.Lines));
            }
            if (news.Card is { } card)
            {
                if (news.Card.Run.Length > 0)
                    Bot.Growth.Took(folder, name, Bot.Growth.Minutes(card.Run), card.Kills, card.Exp, card.Yang, card.Deaths, card.Mode is "Farm" or "", card.Level, DateTime.Now, card.Money, card.Use, card.Potions, card.Place, card.Bonus, card.Mode is "Balık");
                if (card is { LevelExp: long exp, LevelLeft: long left })
                    Goals.Learn(folder, card.Level, exp, left);
                if (card.Death is { } death)
                {
                    DeathBook.Took(folder, name, death);
                    card = card with { Death = null };
                }
                if (card.Link is { } link)
                {
                    LinkBook.Took(folder, name, link, card.Vpn, [], DateTime.Now);
                    card = card with { Link = null };
                }
                if (card.Got is { } got)
                {
                    DayItems.Took(folder, name, got);
                    card = card with { Got = null };
                }
                if (card is { Bag: { } bag, Money: long money })
                {
                    Wealth.Save(folder, name, new BagNote(DateTime.Now, money, bag));
                    card = card with { Bag = null };
                }
                File.WriteAllText(Path.Combine(folder, name + StatusEnd), JsonSerializer.Serialize(string.IsNullOrEmpty(card.Name) ? card with { Name = name } : card));
            }
        }
    }

    internal static string SafeName(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    /// <summary>For the tests: nothing waiting, nobody known.</summary>
    internal static void Forget()
    {
        lock (Gate)
        {
            Waiting.Clear();
            Live.Clear();
            _liveName = "";
            (_name, _sentName, _card) = ("", "", null);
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

    /// <summary>A bot's state and when it was written; null: none, or being written just now.</summary>
    internal static (BotCard Card, DateTime Seen)? CardOf(string folder, string key, DateTime but = default)
    {
        try
        {
            var state = new FileInfo(Path.Combine(folder, key + AllLogs.StatusEnd));
            if (state.Exists && state.LastWriteTimeUtc != but)
            {
                using var s = new FileStream(state.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (s.Length is > 0 and < 16 * 1024 && JsonSerializer.Deserialize<BotCard>(s) is { } card)
                    return (card, state.LastWriteTimeUtc);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return null;
    }

    public List<string> Read()
    {
        if (CardOf(folder, key, SeenUtc) is var (card, seen))
            (Card, SeenUtc) = (card, seen);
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
