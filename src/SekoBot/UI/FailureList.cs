using System.Text.Json;
using System.Text.RegularExpressions;

namespace SekoBot.UI;

/// <summary>
/// What failed (the user: "sadece hatalar, düzeltilmesi gereken, başarılı olamamış şeyler … 1 saat sonra bota bakınca
/// hemen hata varmış diye görsem"): the log's lines telling something wasn't done, kept (the same one counted, not
/// repeated) till the user clears them, in a file too (PARDUS restarts on every update). Thread-safe.
/// </summary>
internal sealed partial class FailureList(string? path)
{
    internal sealed record Entry(DateTime First, DateTime Last, string Text, int Count);

    private const int Most = 30;
    private readonly object _gate = new();
    private List<Entry>? _entries;

    /// <summary>A log line telling something failed (not a game message, not a thing the bot meant).</summary>
    public static bool IsFailure(string line)
    {
        string l = line.ToLower(new System.Globalization.CultureInfo("tr-TR"));
        // Not failures: the game's own messages, things the bot meant, the farm's everyday (an item someone else's, out of
        // reach, a hit while looking at the bag).
        string[] not = ["oyun mesajı", "vuruldu", "adı okununca", "satılmadı: iksir", "toplandı:", "eşya alınamadı", "eşya kısa sürede alınamadı",
            "olunduğu hâlde alınamadı", "sahipli eşya",
            // The farm's everyday too (the user 2026-12-12: "yan panelde sürekli bi ton hata mesajı çıkıyor"): the ten
            // minutes' count of the names read, items left among others, a mob not reached, a shop tried again.
            "yerdeki adlar (son", "hiçbiri alınamadı", "tıklandığı hâlde alınamadı", "varılamadı; başkasına", "birazdan yeniden deneniyor", "takılma:",
            // About half of 1,400 lines taken for failures (2027-01-02): a group or an item left or tried again, the run's map
            // summary, a login tried, points waiting for a fight to end. They pushed the real ones out of the list.
            "gruba ulaşılamadı; bırakıldı", "etrafından dolanıldı;", "sunucu açılmadıysa", "bir kez daha denenecek", "yarıda kaldı (saldırı geldi)"];
        if (not.Any(l.Contains))
            return false;
        string[] words = ["amadı", "emedi", "açılmadı", "olmadı", "yarıda bırakıldı", "yarıda kaldı", "kalmadı", "bitti!", "hata"];
        return words.Any(l.Contains);
    }

    /// <summary>What a line telling something was done puts right (2027-01-02: "bot yeniden başlatılana kadar denenmeyecek"
    /// still stood there after the point was given).</summary>
    private static readonly (string Done, string[] Solves)[] PutRight =
    [
        // (A point is given with a real click: the game did come forward.)
        ("Puan verildi:", ["Puan dağıtma yarıda kaldı", "Oyun penceresi öne getirilemedi"]),
        ("Oyun penceresi başlık çubuğuna tıklanarak öne getirildi", ["Oyun penceresi öne getirilemedi", "Oyun penceresi başlık çubuğuna tıklanarak da"]),
        ("Market dükkanı açıldı", ["Market dükkanı açılmadı"]),
        ("sürümüne güncellendi; kaldığı yerden devam", ["ama iş başlatılamadı"]),
    ];

    /// <summary>The failures this line puts right are taken out.</summary>
    private void Solve(string line)
    {
        string[] solved = [.. PutRight.Where(r => line.Contains(r.Done, StringComparison.Ordinal)).SelectMany(r => r.Solves)];
        if (solved.Length == 0)
            return;
        lock (_gate)
        {
            if (Entries().RemoveAll(e => solved.Any(s => e.Text.Contains(s, StringComparison.Ordinal))) > 0)
                Save();
        }
    }

    /// <summary>The line without its leading emoji.</summary>
    private static string Plain(string line)
    {
        string t = line.Trim();
        int i = 0;
        while (i < t.Length && !char.IsLetterOrDigit(t[i]) && t[i] != '"' && t[i] != '(')
            i++;
        return t[i..].Trim();
    }

    /// <summary>The same failure whatever its numbers (metres, tries, error codes); an item's +0 … +9 tells it from another.</summary>
    private static string Key(string text) => Numbers().Replace(text, "#");

    [GeneratedRegex(@"(?<![+\d])\d+(?:[.,]\d+)*")]
    private static partial Regex Numbers();

    private List<Entry> Entries()
    {
        if (_entries != null)
            return _entries;
        _entries = [];
        try
        {
            if (path != null && File.Exists(path))
                _entries = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(path)) ?? [];
            // Kept before a line was no more counted a failure: gone.
            _entries = [.. _entries.Where(e => IsFailure(e.Text)).GroupBy(e => Key(e.Text))
                .Select(g => g.MaxBy(e => e.Last)! with { First = g.Min(e => e.First), Count = g.Sum(e => e.Count) }).OrderBy(e => e.Last)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return _entries;
    }

    private void Save()
    {
        if (path == null)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Config.Trouble.WriteSafely(path, JsonSerializer.Serialize(_entries));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>A log line: kept when it tells a failure (true).</summary>
    public bool Add(DateTime at, string line)
    {
        if (!IsFailure(line))
        {
            Solve(line);
            return false;
        }
        string text = Plain(line);
        lock (_gate)
        {
            var all = Entries();
            int k = all.FindIndex(e => Key(e.Text) == Key(text));
            if (k >= 0)
            {
                var was = all[k];
                all.RemoveAt(k);
                all.Add(was with { Last = at, Text = text, Count = was.Count + 1 });
            }
            else
                all.Add(new Entry(at, at, text, 1));
            if (all.Count > Most)
                all.RemoveRange(0, all.Count - Most);
            Save();
        }
        return true;
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<Entry> Items()
    {
        lock (_gate)
            return [.. Entries().AsEnumerable().Reverse()];
    }

    public void Clear()
    {
        lock (_gate)
        {
            Entries().Clear();
            Save();
        }
    }
}
