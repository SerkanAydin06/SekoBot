using System.Text.Json;

namespace SekoBot.UI;

/// <summary>
/// What failed (the user: "sadece hatalar, düzeltilmesi gereken, başarılı olamamış şeyler … 1 saat sonra bota bakınca
/// hemen hata varmış diye görsem"): the log's lines telling something wasn't done, kept (the same one counted, not
/// repeated) till the user clears them, in a file too (PARDUS restarts on every update). Thread-safe.
/// </summary>
internal sealed class FailureList(string? path)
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
            "yerdeki adlar (son", "hiçbiri alınamadı", "tıklandığı hâlde alınamadı", "varılamadı; başkasına", "birazdan yeniden deneniyor", "takılma:"];
        if (not.Any(l.Contains))
            return false;
        string[] words = ["amadı", "emedi", "açılmadı", "olmadı", "yarıda bırakıldı", "yarıda kaldı", "kalmadı", "bitti!", "hata"];
        return words.Any(l.Contains);
    }

    /// <summary>The line without its leading emoji and the numbers that change each time (so the same failure is one).</summary>
    private static string Plain(string line)
    {
        string t = line.Trim();
        int i = 0;
        while (i < t.Length && !char.IsLetterOrDigit(t[i]) && t[i] != '"' && t[i] != '(')
            i++;
        return t[i..].Trim();
    }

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
            _entries.RemoveAll(e => !IsFailure(e.Text));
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
            return false;
        string text = Plain(line);
        lock (_gate)
        {
            var all = Entries();
            int k = all.FindIndex(e => e.Text == text);
            if (k >= 0)
            {
                var was = all[k];
                all.RemoveAt(k);
                all.Add(was with { Last = at, Count = was.Count + 1 });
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
