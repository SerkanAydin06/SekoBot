using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

public class RunCurveTests
{
    private static readonly DateTime T = new(2026, 12, 24, 12, 1, 0);

    [Fact]
    public void What_was_earned_goes_into_its_five_minutes()
    {
        var c = new RunCurve();
        c.Note(new(T, 5000, 50, 100, 1, 0));                                   // first seen: earned before, who knows when
        c.Note(new(T.AddMinutes(1), 5600, 56, 100, 1, 0, T));
        c.Note(new(T.AddMinutes(5), 6000, 60, 130, 2, 1, T));
        var w = c.Window(T.AddMinutes(12), 4);
        Assert.Equal([null, 600L, 400L, null], w.Select(s => s?.Exp));
        Assert.Equal((0, 1), (w[1]!.Deaths, w[1]!.Sales));
        Assert.Equal((4, 30L, 1, 1, 0), (w[2]!.Kills, w[2]!.Yang, w[2]!.Deaths, w[2]!.Levels, w[2]!.Sales));
    }

    [Fact]
    public void A_restart_that_goes_on_counts_nothing_twice()
    {
        var c = new RunCurve();
        c.Note(new(T, 1_000_000, 900, 0, 0, 0));
        c.Note(new(T.AddSeconds(30), 0, 0, 0, 0, 0));                          // started again: 0 for a moment
        c.Note(new(T.AddSeconds(40), 1_000_200, 901, 0, 0, 0));                // then the run goes on
        Assert.Equal((200L, 1), (c.Steps.Sum(s => s.Exp), c.Steps.Sum(s => s.Kills)));
        // A new run by the user counts from 0.
        c.Note(new(T.AddMinutes(30), 300, 3, 0, 0, 0));
        c.Note(new(T.AddMinutes(31), 500, 5, 0, 0, 0));
        Assert.Equal((700L, 6), (c.Steps.Sum(s => s.Exp), c.Steps.Sum(s => s.Kills)));
    }
}
