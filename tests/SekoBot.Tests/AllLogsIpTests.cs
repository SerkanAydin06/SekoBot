using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class AllLogsIpTests
{
    private static BotCard Card(string name, string ip) =>
        new(name, 1, "", Tone.Neutral, true, null, null, null, null, null, 0, 0, 0, 0, "", "", ip);

    [Fact]
    public void SameAddressOnTwoBotsIsFound()
    {
        var twice = AllLogsForm.Twice([Card("a", "1.1.1.1"), Card("b", "2.2.2.2"), Card("c", "1.1.1.1"), Card("d", ""), Card("e", "")]);
        Assert.Equal(["1.1.1.1"], twice);
    }

    [Fact]
    public void OldStatusWithoutAddressStillReads()
    {
        var card = System.Text.Json.JsonSerializer.Deserialize<BotCard>("""{"Name":"x","Level":3,"Now":"","Tone":0,"Running":true,"Kills":1,"Exp":2,"Yang":3,"Deaths":0,"Run":""}""");
        Assert.NotNull(card);
        Assert.Equal("", card!.Ip ?? "");
    }

    [Fact]
    public void PickUpDetailsAreHidden()
    {
        Assert.True((AllLogsForm.Story("2026-12-22 [10:00:00] 🔬 Z 1× 200 ms")!.Topic == LogTopic.Detail));
        Assert.False((AllLogsForm.Story("2026-12-22 [10:00:00] ⭐ Yere düştü")!.Topic == LogTopic.Detail));
    }

    [Theory]
    [InlineData(1_000_000, "1 sa 20 dk", 750_000L)]
    [InlineData(200_000, "15 dk", 800_000L)]
    [InlineData(900_000, "3 sa", 300_000L)]
    [InlineData(5_000, "2 dk", null)]
    [InlineData(5_000, "", null)]
    [InlineData(0, "40 dk", null)]
    public void HourlyFromTheTimeShown(long exp, string run, long? hourly) => Assert.Equal(hourly, AllLogsForm.PerHour(exp, run));
}
