using SekoBot.Bot;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

public class KillLineTests
{
    [Fact]
    public void The_games_kill_line_names_killer_and_victim()
    {
        Assert.Equal(("Sterek", "IFaRaMiR"), SocialWatch.KillOf(new ChatLine(-1, "", 0, "Sterek öldürdü: IFaRaMiR.")));
        Assert.Null(SocialWatch.KillOf(new ChatLine(5, "Ali", 20, "Sterek öldürdü: IFaRaMiR.")));   // a player typing it
        Assert.Null(SocialWatch.KillOf(new ChatLine(-1, "", 0, "9 tane Yabani Köpek öldürdün.")));
    }
}
