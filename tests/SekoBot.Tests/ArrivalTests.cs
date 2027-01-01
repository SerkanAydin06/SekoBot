using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

public class ArrivalTests
{
    private static readonly DateTime T = new(2027, 1, 1, 19, 54, 39);
    private static DateTime At(double seconds) => T.AddSeconds(seconds);

    [Fact]
    public void The_name_of_the_character_before_is_waited_out()
    {
        // As it was at the first change of accounts: the old name for some seconds, then the right one.
        var a = new Arrival();
        Assert.Equal(Arrival.Seen.Wait, a.Look("Germenyum", "BigBoshy", At(0)));
        Assert.Equal(Arrival.Seen.Wait, a.Look("Germenyum", "BigBoshy", At(4)));
        Assert.Equal(Arrival.Seen.Wait, a.Look("Germenyum", "Germenyum", At(6)));
        Assert.Equal(Arrival.Seen.Wait, a.Look("Germenyum", "Germenyum", At(12)));
        Assert.Equal(Arrival.Seen.Ready, a.Look("Germenyum", "Germenyum", At(14)));
    }

    [Fact]
    public void Another_character_that_stays_is_not_played()
    {
        var a = new Arrival();
        Assert.Equal(Arrival.Seen.Wait, a.Look("Germenyum", "Ali", At(0)));
        Assert.Equal(Arrival.Seen.Other, a.Look("Germenyum", "Ali", At(20)));
        a.Reset();
        Assert.Equal(Arrival.Seen.Wait, a.Look("Germenyum", "Ali", At(30)));
    }

    [Fact]
    public void Whoever_comes_in_is_played_when_nobody_is_meant()
    {
        var a = new Arrival();
        Assert.Equal(Arrival.Seen.Wait, a.Look("", "Ali", At(0)));
        Assert.Equal(Arrival.Seen.Ready, a.Look("", "Ali", At(8)));
    }
}
