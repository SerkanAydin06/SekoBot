using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using SekoBot.Capture;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace SekoBot.Vision;

/// <summary>
/// The chat over the skill bar read as text with Windows' own Turkish text reader (nothing downloaded): the game
/// writes there the yang won and the items picked up. Players' lines ("Lv.20 Ad: …") are left out.
/// </summary>
internal static class ChatText
{
    /// <summary>Where the chat's lines are (of the width / height).</summary>
    private const double Left = 0.21, Right = 0.75, Top = 0.70, Bottom = 0.955;
    /// <summary>The small writing made this many times bigger for the reader.</summary>
    private const int Scale = 2;

    private static OcrEngine? _engine;
    private static bool _tried;

    /// <summary>Windows' Turkish text reader (null: not on this computer).</summary>
    internal static OcrEngine? Engine
    {
        get
        {
            if (!_tried)
            {
                _tried = true;
                try { _engine = OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("tr")) ?? OcrEngine.TryCreateFromUserProfileLanguages(); }
                catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ArgumentException or TypeLoadException) { _engine = null; }
            }
            return _engine;
        }
    }

    public static bool Available => Engine != null;

    /// <summary>
    /// The game's own lines are pure yellow (red as much as green, no blue; seen: ffff00, d2d204); players' lines
    /// (turquoise, white, green) and mobs' names over the chat (red) are not.
    /// </summary>
    private static bool Yellow(byte r, byte g, byte b) => r >= 80 && g >= 80 && Math.Abs(r - g) <= Math.Max(16, r / 6) && b * 3 <= r;

    /// <summary>
    /// The chat's piece of the screen, made bigger, only its yellow writing kept (black on white, the rest left out):
    /// taken on the looking thread, read on another.
    /// </summary>
    public static (byte[] Data, int Width, int Height)? Cut(Frame frame)
    {
        int w = frame.Width, h = frame.Height;
        if (w < 200 || h < 150)
            return null;
        int x0 = (int)(w * Left), x1 = (int)(w * Right), y0 = (int)(h * Top), y1 = Math.Min(h, (int)(h * Bottom));
        int cw = (x1 - x0) * Scale, ch = (y1 - y0) * Scale;
        var data = new byte[cw * ch * 4];
        var src = frame.Data;
        for (int y = 0; y < ch; y++)
        {
            int row = (y0 + y / Scale) * frame.Stride;
            for (int x = 0; x < cw; x++)
            {
                int s = row + (x0 + x / Scale) * 4, d = (y * cw + x) * 4;
                byte r = src[s + 2], g = src[s + 1], b = src[s];
                byte v = Yellow(r, g, b) ? (byte)Math.Max(0, 255 - Math.Min(255, r * 5 / 4)) : (byte)255;
                data[d] = data[d + 1] = data[d + 2] = v;
                data[d + 3] = 255;
            }
        }
        return (data, cw, ch);
    }

    /// <summary>The lines written in the piece, top to bottom (empty: none, or no reader).</summary>
    public static async Task<List<string>> Read((byte[] Data, int Width, int Height) piece)
    {
        var engine = Engine;
        if (engine == null)
            return [];
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(piece.Data.AsBuffer(), BitmapPixelFormat.Bgra8, piece.Width, piece.Height, BitmapAlphaMode.Premultiplied);
        var result = await Recognize(engine, bitmap);
        return result.Lines.Select(l => l.Text.Trim()).Where(t => t.Length > 0).ToList();
    }

    /// <summary>The reader reads one picture at a time ("RecognizeAsync operation is already running": the name and the
    /// HP of the character window read together, neither read): every reading waits its turn here.</summary>
    private static readonly SemaphoreSlim Turn = new(1, 1);

    internal static async Task<Windows.Media.Ocr.OcrResult> Recognize(Windows.Media.Ocr.OcrEngine engine, SoftwareBitmap bitmap)
    {
        await Turn.WaitAsync();
        try { return await engine.RecognizeAsync(bitmap); }
        finally { Turn.Release(); }
    }
}

/// <summary>
/// What the chat told this session (the game writes "18 Yang Kazandın." and "Hilal Kılıç+0 Kazandın."): the yang won
/// and the items picked up, counted by name. The chat scrolls: a line already counted in the last read is not counted
/// again (the reads are lined up, a line the reader missed once or a letter read otherwise doesn't matter).
/// </summary>
internal sealed class ChatTally
{
    private List<string> _shown = [];
    /// <summary>The item lines counted lately, with the line over each and the read they were counted at: the same
    /// line read again a moment later (a letter read otherwise, or missed one read) not counted again (seen: one
    /// "Büyük Balta+0" counted three times in three seconds; the bag had one).</summary>
    private readonly List<(string Item, string[] Over, int Read)> _counted = [];
    /// <summary>Lines over an item line looked at to tell it again (the players' lines in between are read otherwise
    /// at times: one line alike is enough).</summary>
    internal const int OverLines = 3;
    /// <summary>The same item counted twice within a few reads: both reads of the chat (written to the log, to see why).</summary>
    public string? Doubt { get; private set; }
    private int _reads;
    private List<string> _last = [];
    /// <summary>A line counted is remembered for this many reads (about a second each).</summary>
    internal const int RecountReads = 15;
    /// <summary>The first read only learns what the chat already showed (won before this session).</summary>
    private bool _primed;

    /// <summary>
    /// An item's name that is only the start of a known one's and no item itself: the line half read (2026-12-10:
    /// "Barbar Kazandın." read a moment before "Barbar Kılıcı+0 Kazandın.", counted as an item of its own and the bag
    /// slot named so). Not counted; the whole line counts when read.
    /// </summary>
    public static Func<string, bool> CutShort { get; set; } = _ => false;
    /// <summary>Whether a name is a saved item's (an unknown one is a misread line: matched to a counted one more loosely).</summary>
    public static Func<string, bool> Known { get; set; } = _ => true;

    public long Yang { get; private set; }
    public Dictionary<string, int> Items { get; } = new(StringComparer.OrdinalIgnoreCase);
    public int ItemCount => Items.Values.Sum();

    /// <summary>What was counted before PARDUS restarted (an update) added back.</summary>
    public void Restore(long yang, IReadOnlyDictionary<string, int> items)
    {
        Yang += yang;
        foreach (var (name, count) in items)
            Items[name] = Items.GetValueOrDefault(name) + count;
    }

    /// <summary>"… Kazandın."; the ı may be read as any one sign ("Kazandrn", "Kazand[n"; 2026-12-11: 19 lines lost).</summary>
    private static readonly Regex Won = new(@"^(?<what>.+?)\s+[Kk]azand\Sn\s*[.,]?\s*$", RegexOptions.CultureInvariant);
    // The word misread too (2026-12-10/11: "27 Yana", "27" alone, "Ana", "Yarıg" counted as items picked up, a bag slot each).
    private static readonly Regex YangWon = new(@"^(?<n>\d{1,3}(?:[.,]\d{3})+|\d+)(?:\s*[Yy]?[Aa][nr][ıi]?[gqa9]?)?$", RegexOptions.CultureInvariant);
    private static readonly Regex YangWord = new(@"^[Yy]?[Aa][nr][ıi]?[gqa9]?$", RegexOptions.CultureInvariant);
    private static readonly Regex YangGarbled = new(@"^(?<n>\d{1,3}(?:[.,]\d{3})+|\d+)\s+Y\S*(?:\s+\S+)?$", RegexOptions.CultureInvariant);
    /// <summary>How many of an item, if written ("(3)", "x3", "3 adet").</summary>
    private static readonly Regex Many = new(@"^(?:(?<n>\d+)\s*adet\s+(?<name>.+)|(?<name>.+?)\s*(?:\(\s*x?\s*(?<n>\d+)\s*\)|\s+x\s*(?<n>\d+)))$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>What a new line won: yang, or an item (and how many); null: no such line (a player's, the bag-full warning…).</summary>
    internal static (long Yang, string? Item, int Count)? Parse(string line)
    {
        if (line.Contains(':') || Won.Match(line.Trim()) is not { Success: true } won)
            return null;
        string what = won.Groups["what"].Value.Trim(' ', '"', '\'', '[', ']', '.', '•', '*');
        // Specks read as quote marks inside it too ("50 'Yang", 2026-12-11 counted as an item).
        if (YangWon.Match(Regex.Replace(what, "['\"`´‘’]", "")) is { Success: true } y)
            return long.TryParse(y.Groups["n"].Value.Replace(".", "").Replace(",", ""), out long amount) ? (amount, null, 0) : null;
        if (YangWord.IsMatch(Regex.Replace(what, "['\"`´‘’]", "")))
            return (0, null, 0);
        // The amount read as signs only ("-.2 Yarıg", 2026-12-11 19:34 counted as an item): yang, its amount not known.
        if (what.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: >= 2 } words
            && YangWord.IsMatch(Regex.Replace(words[^1], "['\"`´‘’]", "")) && !words[..^1].Any(w => w.Any(char.IsLetter)))
            return (0, null, 0);
        // A number then a garbled word starting with Y ("22 Y eır-ıg", 2026-12-11 05:41): yang; no item reads so.
        if (YangGarbled.Match(what) is { Success: true } g)
            return long.TryParse(g.Groups["n"].Value.Replace(".", "").Replace(",", ""), out long some) ? (some, null, 0) : null;
        // The upgrade the reader reads as a letter: "+O" is +0, "+l" is +1.
        // Seen 2026-12-06/07 too: "+(j", "+ü", "+û" for +0.
        what = Upgrade(what, "$");
        int count = 1;
        if (Many.Match(what) is { Success: true } m && int.TryParse(m.Groups["n"].Value, out int n) && n > 0)
            (what, count) = (m.Groups["name"].Value.Trim(), n);
        return what.Length >= 2 ? (0, what, count) : null;
    }

    /// <summary>The upgrade the reader read as a letter ("+O" → "+0", "+l" → "+1") where <paramref name="end"/> follows it.</summary>
    private static string Upgrade(string s, string end)
    {
        s = Regex.Replace(s, @"\+\s*\(j(?=" + end + ")", "+0");
        return Regex.Replace(s, @"\+\s*([0-9OoQDlIi|üûÜÛøØ]+)(?=" + end + ")", m => "+" + m.Groups[1].Value
            .Replace('O', '0').Replace('o', '0').Replace('Q', '0').Replace('D', '0').Replace('ü', '0').Replace('û', '0').Replace('Ü', '0')
            .Replace('Û', '0').Replace('ø', '0').Replace('Ø', '0').Replace('l', '1').Replace('I', '1').Replace('i', '1').Replace('|', '1'));
    }

    /// <summary>The game's other new lines of the last read (not yang or an item won; not a player's).</summary>
    public List<string> Others { get; } = [];

    /// <summary>
    /// The game saying the item tried isn't the character's (someone else's drop; the user: "başkasının itemini almaya
    /// çalışınca sohbette çıkıyor sarı yazı"). The game's words (seen 2026-12-13): "Kazanmadığın için bu nesneyi
    /// toplayamazsın." (read as "Kazanmadğın", "toplayamazş[n", "toplayamazsrn"); before, never known.
    /// </summary>
    internal static bool NotMine(string line)
    {
        string t = Folded(line);
        return t.Contains("toplayamaz") || t.Contains("nesneyi topla") || t.Contains("kazanmad")
               || t.Contains("ait degil") || t.Contains("senin degil") || t.Contains("sizin degil") || t.Contains("sahibi")
               || t.Contains("baskasina ait") || t.Contains("baskasinin") || t.Contains("alamazsin") || t.Contains("alamazsiniz");
    }

    /// <summary>The game saying the bag is full ("Envanterin dolu. Eşyayı koyacak yer yok.").</summary>
    internal static bool BagFull(string line)
    {
        string t = Folded(line);
        return t.Contains("envanterin dolu") || t.Contains("koyacak yer yok") || t.Contains("envanter dolu");
    }

    /// <summary>The game saying the item tried doesn't fit the bag ("Envanterde yeterli boşluk yok."; a two-slot one with
    /// a few single slots free, 2026-12-15 01:57: the bot pressed for the axe again and again).</summary>
    internal static bool NoRoom(string line)
    {
        string t = Folded(line);
        return !BagFull(line) && (t.Contains("yeterli bosluk") || t.Contains("yeterli yer") || t.Contains("yeterli bos yer"));
    }

    /// <summary>Lower case, the Turkish letters as plain ones (the reader may read either).</summary>
    private static string Folded(string s)
    {
        var b = new System.Text.StringBuilder(s.Length);
        foreach (char c in s.ToLower(new System.Globalization.CultureInfo("tr-TR")))
            b.Append(c switch { 'ı' or 'i' or 'î' => 'i', 'ğ' => 'g', 'ş' => 's', 'ç' => 'c', 'ö' => 'o', 'ü' => 'u', _ => c });
        return b.ToString();
    }

    /// <summary>The chat as read now: what its new lines won (yang added, items counted), the item lines.</summary>
    public List<(string Item, int Count)> Feed(IReadOnlyList<string> lines)
    {
        int from = _primed ? FirstNew(_shown, lines) : lines.Count;
        _primed = true;
        _shown = [.. lines];
        Others.Clear();
        Doubt = null;
        var before = _last;
        _last = [.. lines];
        _reads++;
        _counted.RemoveAll(c => _reads - c.Read > RecountReads);
        var items = new List<(string, int)>();
        for (int i = from; i < lines.Count; i++)
        {
            if (Parse(lines[i]) is not var (yang, item, count))
            {
                if (!lines[i].Contains(':') && lines[i].Length >= 6)
                    Others.Add(lines[i]);
                continue;
            }
            if (item != null && CutShort(item))
                continue;
            if (item != null)
            {
                // Under the same lines as one counted lately (one of the few over it alike; the same item's lines
                // not looked at: two taken one after another still counted): that one read again. At the top (nothing
                // over it): read again if counted a moment ago.
                var over = Enumerable.Range(Math.Max(0, i - OverLines), Math.Min(i, OverLines)).Select(k => lines[k])
                    .Where(l => !(Parse(l) is (_, { } o, _) && Same(o, item))).ToArray();
                // A name no item has, near one counted a moment ago: that line misread ("Bambu Kıtpct+()" of "Bambu Kılıcı+0",
                // 2026-12-11 10:06 counted twice).
                var lately = _counted.Where(c => Same(c.Item, item) || !Known(item) && _reads - c.Read <= 3 && Misread(c.Item, item)).ToList();
                // Right under the same item's line: one more taken if that run of lines is longer than the last read had.
                int run = Run(lines, i, item);
                bool again = run > 1
                    ? run <= Enumerable.Range(0, before.Count).Select(k => Run(before, k, item)).DefaultIfEmpty(0).Max()
                    : lately.Any(c => over.Any(l => c.Over.Any(o => Same(o, l))))
                      || i == 0 && lately.Any(c => _reads - c.Read <= 3);
                if (again)
                    continue;
                if (lately.Count > 0)
                    Doubt = $"{item} kısa sürede yine sayıldı. Önceki okuma: [{string.Join(" | ", before)}] · şimdiki: [{string.Join(" | ", lines)}]";
                _counted.Add((item, over, _reads));
            }
            Yang += yang;
            if (item != null)
            {
                string name = Items.Keys.FirstOrDefault(k => Alike(k, item)) ?? item;
                Items[name] = Items.GetValueOrDefault(name) + count;
                // The line's own count (the bag gets what came in; the session's total was added to the stack before).
                items.Add((name, count));
            }
        }
        return items;
    }

    /// <summary>How many lines in a row end at this one telling the same item.</summary>
    private static int Run(IReadOnlyList<string> lines, int at, string item)
    {
        int n = 0;
        for (int k = at; k >= 0 && Parse(lines[k]) is (_, { } o, _) && Same(o, item); k--)
            n++;
        return n;
    }

    /// <summary>
    /// The first of the new read's lines not in the last read: after the last one both share (lined up in order,
    /// the most lines alike).
    /// </summary>
    private static int FirstNew(IReadOnlyList<string> before, IReadOnlyList<string> now)
    {
        int n = before.Count, m = now.Count;
        // Most often the chat just scrolled: the last read's last lines are this one's first.
        for (int k = Math.Min(n, m); k > 0; k--)
        {
            bool same = true;
            for (int i = 0; i < k && same; i++)
                same = Same(before[n - k + i], now[i]);
            if (same)
                return k;
        }
        // Else (a line missed by the reader once): lined up.
        var best = new int[n + 1, m + 1];
        for (int i = 1; i <= n; i++)
            for (int j = 1; j <= m; j++)
                best[i, j] = Same(before[i - 1], now[j - 1]) ? best[i - 1, j - 1] + 1 : Math.Max(best[i - 1, j], best[i, j - 1]);
        if (best[n, m] == 0)
            return 0;
        // Back along the alignment to the last of the new read's lines that is an old one.
        for (int i = n, j = m; i > 0 && j > 0;)
        {
            if (Same(before[i - 1], now[j - 1]) && best[i, j] == best[i - 1, j - 1] + 1)
                return j;
            if (best[i - 1, j] >= best[i, j - 1])
                i--;
            else
                j--;
        }
        return 0;
    }
    /// <summary>The same line read twice (the reader may get a letter or two otherwise).</summary>
    internal static bool Alike(string a, string b)
    {
        // "Büyük Balta+0" and "Büyük Balta+O" one line (seen 2026-12-09: the same line counted again, 15 times a night).
        a = Plain(Upgrade(a, @"\s|$"));
        b = Plain(Upgrade(b, @"\s|$"));
        if (a == b)
            return true;
        // "18 Yang" and "19 Yang" are two lines: the numbers must be the same.
        if (!a.Where(char.IsDigit).SequenceEqual(b.Where(char.IsDigit)))
            return false;
        int longest = Math.Max(a.Length, b.Length);
        return longest > 0 && Distance(a, b) <= Math.Max(1, longest / 8);
    }

    /// <summary>
    /// The same line of the chat read again (lining up the reads): a few more letters may be read wrong in a line seen
    /// before (one read "Zincir Kapşon", the next "Zincir Kapşarl"), the numbers still the same.
    /// </summary>
    /// <summary>An unknown name read off a counted one: the same start, letters off by at most a third.</summary>
    internal static bool Misread(string counted, string read)
    {
        string a = Plain(Upgrade(counted, @"\s|$")), b = Plain(Upgrade(read.Replace("+()", "+0"), @"\s|$"));
        int longest = Math.Max(a.Length, b.Length);
        return longest >= 8 && a.Length >= 4 && b.StartsWith(a[..4], StringComparison.Ordinal) && Distance(a, b) <= longest / 3;
    }

    internal static bool Same(string a, string b)
    {
        if (Alike(a, b))
            return true;
        a = Plain(Upgrade(a, @"\s|$"));
        b = Plain(Upgrade(b, @"\s|$"));
        if (!a.Where(char.IsDigit).SequenceEqual(b.Where(char.IsDigit)))
            return false;
        int longest = Math.Max(a.Length, b.Length);
        return longest >= 12 && Distance(a, b) <= longest / 5;
    }

    private static string Plain(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int prev = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int keep = row[j];
                row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), prev + (a[i - 1] == b[j - 1] ? 0 : 1));
                prev = keep;
            }
        }
        return row[b.Length];
    }
}
