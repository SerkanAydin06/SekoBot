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

    /// <summary>The same name read with a letter or two otherwise (the i's aside): one letter in names under 8, two in
    /// longer ones.</summary>
    public static bool Alike(string a, string b)
    {
        string x = CharacterSettings.Fold(a), y = CharacterSettings.Fold(b);
        if (x == y)
            return true;
        int most = Math.Max(x.Length, y.Length) < 8 ? 1 : 2;
        return Math.Abs(x.Length - y.Length) <= most && VisionItems.Distance(x, y, most) <= most;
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
