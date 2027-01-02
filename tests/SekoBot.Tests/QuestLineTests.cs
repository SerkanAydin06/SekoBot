using SekoBot.Bot;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

public class QuestLineTests
{
    [Fact]
    public void The_quests_are_written_with_both_counts()
    {
        Assert.Equal("🔬 Görevler: okunamadı.", BotEngine.QuestLine(null));
        Assert.Equal("🔬 Görevler: yok.", BotEngine.QuestLine([]));
        Assert.Equal("🔬 Görevler: Kurt avı (mob 101, sayı 20, mob sayısı 7, devam) | #5 (mob 0, sayı -1, mob sayısı -1).",
            BotEngine.QuestLine([new(3, 101, "Kurt avı", 20, 7, "devam"), new(5, 0, "", -1, -1, "")]));
        Assert.EndsWith(" ve 2 görev daha.", BotEngine.QuestLine([.. Enumerable.Range(1, 10).Select(i => new QuestView(i, 1, "G", 1, 1, ""))]));
    }

    [Fact]
    public void UnreadableIsToldOnlyWhenItStays()
    {
        int misses = 0;
        Assert.Equal(TimeSpan.FromMinutes(1), BotEngine.NextQuestLook(false, ref misses, out bool tell));
        Assert.False(tell);
        BotEngine.NextQuestLook(true, ref misses, out tell);
        Assert.True(tell);
        for (int i = 1; i <= 3; i++)
        {
            BotEngine.NextQuestLook(false, ref misses, out tell);
            Assert.Equal(i == 3, tell);
        }
    }
}
