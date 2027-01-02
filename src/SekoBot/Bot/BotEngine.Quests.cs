using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>The character's quests, for now only written in the log: which of the two counts is what has to be killed can
/// only be told by watching them while the character fights.</summary>
internal sealed partial class BotEngine
{
    internal static readonly TimeSpan QuestsEvery = TimeSpan.FromMinutes(10);
    private DateTime _questsReadAt;
    private string _questsTold = "";
    private int _questMisses;

    /// <summary>On the perception thread, every ten minutes; written when something changed.</summary>
    private void LookAtQuests(DateTime now)
    {
        // No character in the game (login screen, loading): nothing to read, and no error to tell.
        if (now < _questsReadAt || World == null)
            return;
        var quests = _world?.ReadQuests();
        _questsReadAt = now + NextQuestLook(quests != null, ref _questMisses, out bool tell);
        if (!tell)
            return;
        string told = QuestLine(quests);
        if (told == _questsTold)
            return;
        _questsTold = told;
        _log(told);
    }

    /// <summary>
    /// When to look again, and whether this look is told. Unreadable is told only after three looks a minute apart: while the
    /// character enters or leaves the game it is so for a moment (2027-01-02: three false errors in one day).
    /// </summary>
    internal static TimeSpan NextQuestLook(bool read, ref int misses, out bool tell)
    {
        misses = read ? 0 : misses + 1;
        tell = read || misses >= 3;
        return tell ? QuestsEvery : TimeSpan.FromMinutes(1);
    }

    internal static string QuestLine(IReadOnlyList<QuestView>? quests) => "🔬 Görevler: " + (quests == null ? "okunamadı" : quests.Count == 0 ? "yok"
        : string.Join(" | ", quests.Take(8).Select(q => $"{(q.Name.Length > 0 ? q.Name : "#" + q.Id)} (mob {q.MobId}, sayı {q.DefeatCount}, mob sayısı {q.DefeatMob}{(q.Status.Length > 0 ? ", " + q.Status : "")})"))
          + (quests.Count > 8 ? $" ve {quests.Count - 8} görev daha" : "")) + ".";
}
