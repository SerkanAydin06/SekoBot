using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SekoBot.Config;

namespace SekoBot.Bot;

internal enum TalkKind { Whisper, Near, Sent, Unseen, Failed }

/// <param name="Text">What was said; of one that couldn't be sent, why.</param>
internal sealed record TalkLine(DateTime At, TalkKind Kind, string Text)
{
    public bool Ours => Kind is TalkKind.Sent or TalkKind.Unseen or TalkKind.Failed;
}

/// <summary>What one player and one of our characters wrote to each other.</summary>
internal sealed class Talk(string bot, string who)
{
    public string Bot => bot;
    public string Who => who;
    public int Level { get; set; }
    public List<TalkLine> Lines { get; } = [];
    public DateTime Last => Lines.Count > 0 ? Lines[^1].At : default;
    public string Key => bot + "|" + who;
    /// <summary>What they wrote since; answered (from the phone too), it was read.</summary>
    public int NewSince(DateTime read)
    {
        int answered = Lines.FindLastIndex(l => l.Kind is TalkKind.Sent or TalkKind.Unseen);
        return Lines.Skip(answered + 1).Count(l => !l.Ours && l.At > read);
    }
}

/// <summary>
/// Every bot's messages in one place ("PARDUS Merkez" → Mesajlar), read out of the logs they send to this computer: whispers,
/// what was said beside us, the answers written. The lines are the log's own; their wording is <see cref="SocialWatch"/>'s and
/// <see cref="WhisperSender"/>'s.
/// </summary>
internal sealed partial class Talks
{
    public const string ReadFile = "merkez-okunan.json";
    internal const int KeepDays = 14, MostLines = 300;

    private readonly Dictionary<string, Talk> _talks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _at = new(StringComparer.OrdinalIgnoreCase);

    public IEnumerable<Talk> All => _talks.Values;

    [GeneratedRegex(@"^(\d{4}-\d\d-\d\d) \[(\d\d:\d\d:\d\d)\] (.+)$")]
    private static partial Regex Stamp();
    [GeneratedRegex(@"^(💬 Fısıltı|🗣 Yanımızda yazdı) — (\S+?)(?: \(Sv (\d+)\))?: (.+)$")]
    private static partial Regex Came();
    [GeneratedRegex(@"^✉ Mesaj (gönderildi|yazılıp gönderildi, ama .+?): (\S+) ← ""(.*)""$")]
    private static partial Regex Went();
    [GeneratedRegex(@"^✉ Mesaj gönderilemedi \((\S+?)\): (.+)$")]
    private static partial Regex Failed();

    /// <summary>One line of <paramref name="bot"/>'s log. True when it was a message not known yet.</summary>
    internal bool Take(string bot, string line, DateTime now)
    {
        if (!(line.Contains("💬") || line.Contains("🗣") || line.Contains('✉')) || Stamp().Match(line.TrimEnd()) is not { Success: true } s
            || !DateTime.TryParseExact(s.Groups[1].Value + " " + s.Groups[2].Value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            || now - at > TimeSpan.FromDays(KeepDays))
            return false;
        string text = s.Groups[3].Value;
        if (Came().Match(text) is { Success: true } came)
            return Add(came.Groups[2].Value, new(at, came.Groups[1].Value.EndsWith("Fısıltı", StringComparison.Ordinal) ? TalkKind.Whisper : TalkKind.Near, came.Groups[4].Value.Trim()),
                int.TryParse(came.Groups[3].Value, out int level) ? level : 0);
        if (Went().Match(text) is { Success: true } went)
            return Add(went.Groups[2].Value, new(at, went.Groups[1].Value == "gönderildi" ? TalkKind.Sent : TalkKind.Unseen, went.Groups[3].Value));
        return Failed().Match(text) is { Success: true } failed && Add(failed.Groups[1].Value, new(at, TalkKind.Failed, failed.Groups[2].Value));

        bool Add(string who, TalkLine said, int lv = 0)
        {
            if (who.StartsWith("SYS", StringComparison.Ordinal))
                return false; // the game itself
            string key = bot + "|" + who;
            if (!_talks.TryGetValue(key, out var talk))
                _talks[key] = talk = new Talk(bot, who);
            if (lv > 0)
                talk.Level = lv;
            // (The pool can bring a line that came straight already.)
            int last = talk.Lines.Count - 1;
            while (last >= 0 && talk.Lines[last].At > said.At)
                last--;
            for (int i = last; i >= 0 && talk.Lines[i].At == said.At; i--)
                if (talk.Lines[i] == said)
                    return false;
            talk.Lines.Insert(last + 1, said);
            if (talk.Lines.Count > MostLines)
                talk.Lines.RemoveAt(0);
            return true;
        }
    }

    /// <summary>What came into the logs since the last look. True when there was a message among it.</summary>
    public bool Look(string folder, DateTime now)
    {
        bool any = false;
        if (!Directory.Exists(folder))
            return false;
        foreach (var file in new DirectoryInfo(folder).GetFiles("*" + UI.AllLogs.LogEnd))
        {
            if (now.ToUniversalTime() - file.LastWriteTimeUtc > TimeSpan.FromDays(KeepDays))
                continue;
            string bot = file.Name[..^UI.AllLogs.LogEnd.Length];
            long at = _at.GetValueOrDefault(file.Name);
            if (file.Length < at)
                at = 0; // a new file after the old one filled up
            if (file.Length == at)
                continue;
            try
            {
                using var f = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                f.Position = at;
                var bytes = new byte[f.Length - at];
                int n = f.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
                // Up to the last whole line.
                int end = n == 0 ? 0 : Array.LastIndexOf(bytes, (byte)'\n', n - 1) + 1;
                if (end == 0)
                    continue;
                _at[file.Name] = at + end;
                foreach (var line in Encoding.UTF8.GetString(bytes, 0, end).Split('\n'))
                    any |= Take(bot, line.TrimEnd('\r'), now);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // being written: the next look
        }
        return any;
    }

    // ── What was read already ──

    /// <summary>Till when each talk was read; before <see cref="From"/> all of them were (the first time the page exists).</summary>
    internal sealed class Marks
    {
        public DateTime From { get; set; }
        public Dictionary<string, DateTime> Read { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public DateTime Of(Talk t) => Read.TryGetValue(t.Key, out var at) && at > From ? at : From;
        public int New(Talk t) => t.NewSince(Of(t));

        public static Marks Load(string path, DateTime now)
        {
            try
            {
                if (File.Exists(path) && JsonSerializer.Deserialize<Marks>(File.ReadAllText(path)) is { } kept)
                    return new() { From = kept.From, Read = new(kept.Read, StringComparer.OrdinalIgnoreCase) };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
            return new() { From = now };
        }

        public void Save(string path)
        {
            // Older than what is kept: "From" says it.
            foreach (string old in Read.Where(r => r.Value <= From).Select(r => r.Key).ToList())
                Read.Remove(old);
            Trouble.WriteSafely(path, JsonSerializer.Serialize(this));
        }
    }
}
