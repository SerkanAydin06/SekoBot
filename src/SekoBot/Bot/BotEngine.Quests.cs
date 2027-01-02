using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>The character's quests, for now only written in the log: which of the two counts is what has to be killed can
/// only be told by watching them while the character fights.</summary>
internal sealed partial class BotEngine
{
    internal static readonly TimeSpan QuestsEvery = TimeSpan.FromMinutes(10);
    private DateTime _questsReadAt;
    private string _questsTold = "";

    /// <summary>On the perception thread, every ten minutes; written when something changed.</summary>
    private void LookAtQuests(DateTime now)
    {
        if (now < _questsReadAt)
            return;
        _questsReadAt = now + QuestsEvery;
        string told = QuestLine(_world?.ReadQuests());
        if (told == _questsTold)
            return;
        _questsTold = told;
        _log(told);
    }

    internal static string QuestLine(IReadOnlyList<QuestView>? quests) => "🔬 Görevler: " + (quests == null ? "okunamadı" : quests.Count == 0 ? "yok"
        : string.Join(" | ", quests.Take(8).Select(q => $"{(q.Name.Length > 0 ? q.Name : "#" + q.Id)} (mob {q.MobId}, sayı {q.DefeatCount}, mob sayısı {q.DefeatMob}{(q.Status.Length > 0 ? ", " + q.Status : "")})"))
          + (quests.Count > 8 ? $" ve {quests.Count - 8} görev daha" : "")) + ".";
}
