using SekoBot.Config;

namespace SekoBot.Bot;

/// <summary>
/// The character's name read off the character window (C) changes only when two looks in a row agree. The text reader
/// now and then misreads one look ("HaViTi" read "İTİ", "HZVİTİ", "!İTİ"): each was taken as a new character, its
/// settings (an empty farm area) put in for a minute and the session's EXP counted from zero again.
/// </summary>
internal sealed class NameVote
{
    private string? _pending;

    /// <summary>The same name read with a letter or a few otherwise (the i's aside): one letter in names under 8, three in
    /// longer ones of the same length ("Marnitaw" for "Nargitay", 2026-12-12 06:41 and 09:18: twice in a row would have
    /// made a new character with fresh settings), else two.</summary>
    public static bool Alike(string a, string b)
    {
        string x = CharacterSettings.Fold(a), y = CharacterSettings.Fold(b);
        if (x == y)
            return true;
        int most = Math.Max(x.Length, y.Length) < 8 ? 1 : x.Length == y.Length ? 3 : 2;
        return Math.Abs(x.Length - y.Length) <= most && VisionItems.Distance(x, y, most) <= most;
    }

    /// <summary>
    /// The name's end or start alone (its other letters under something on the window: "itay", "'itay", "I'itay" read for
    /// "Nargitay" again and again, 2026-12-11): not another character. Read so twice it made one, with fresh settings.
    /// </summary>
    public static bool Piece(string current, string read)
    {
        string whole = CharacterSettings.Fold(current);
        string part = new([.. CharacterSettings.Fold(read).Where(char.IsLetterOrDigit)]);
        // The odd sign read for a cut letter ("I'itay": the reader's guess at "g"): one letter more may stand before it.
        string trimmed = part.Length > 1 ? part[1..] : part;
        bool cut(string p) => p.Length >= 3 && p.Length < whole.Length && (whole.EndsWith(p, StringComparison.Ordinal) || whole.StartsWith(p, StringComparison.Ordinal));
        return cut(part) || cut(trimmed) && read.Any(c => !char.IsLetterOrDigit(c));
    }

    /// <summary>True: the read name taken (the same as now, the first ever, or read twice in a row).</summary>
    public bool Take(string? current, string read)
    {
        if (current == null || CharacterSettings.Fold(current) == CharacterSettings.Fold(read)
            || _pending != null && CharacterSettings.Fold(_pending) == CharacterSettings.Fold(read))
        {
            _pending = null;
            return true;
        }
        _pending = read;
        return false;
    }
}
