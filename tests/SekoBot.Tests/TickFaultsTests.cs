using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

/// <summary>A tick error that comes and goes is told once; one that stays is summed up, then the bot is stopped.</summary>
public class TickFaultsTests
{
    private static readonly TimeSpan T0 = TimeSpan.FromMinutes(10);
    private static TimeSpan At(double seconds) => T0 + TimeSpan.FromSeconds(seconds);

    private static Exception Error(string message = "okunamadı")
    {
        try { throw new InvalidOperationException(message); }
        catch (InvalidOperationException ex) { return ex; }
    }

    [Fact]
    public void The_first_error_is_told_with_its_detail()
    {
        var faults = new TickFaults();
        var first = faults.Failed(Error(), At(0));
        Assert.Equal("Analiz hatası: okunamadı", first.Log);
        Assert.True(first.Detail);
        Assert.False(first.GiveUp);
        Assert.True(faults.Failing);
    }

    [Fact]
    public void The_same_error_again_is_not_written_on_every_tick()
    {
        var faults = new TickFaults();
        faults.Failed(Error(), At(0));
        for (int i = 1; i < 20; i++)
        {
            var again = faults.Failed(Error(), At(i * 0.1));
            Assert.Null(again.Log);
            Assert.False(again.Detail);
        }
    }

    [Fact]
    public void An_error_that_stays_is_summed_up_once_a_minute()
    {
        var faults = new TickFaults();
        faults.Failed(Error(), At(0));
        // A good tick now and then keeps the bot going, but the same error keeps coming: one summary a minute.
        string? summary = null;
        for (int s = 1; s <= 61; s++)
            summary = faults.Failed(Error(), At(s)).Log ?? summary;
        Assert.NotNull(summary);
        Assert.Contains("sürüyor", summary);
        Assert.Contains("kez", summary);
    }

    [Fact]
    public void Another_error_is_told_at_once()
    {
        var faults = new TickFaults();
        faults.Failed(Error("bir"), At(0));
        var other = faults.Failed(Error("iki"), At(0.1));
        Assert.Equal("Analiz hatası: iki", other.Log);
        Assert.True(other.Detail);
    }

    [Fact]
    public void Half_a_minute_without_a_good_tick_stops_the_bot_once()
    {
        var faults = new TickFaults();
        Assert.False(faults.Failed(Error(), At(0)).GiveUp);
        Assert.False(faults.Failed(Error(), At(29)).GiveUp);
        Assert.True(faults.Failed(Error(), At(30)).GiveUp);
        Assert.False(faults.Failed(Error(), At(31)).GiveUp);
    }

    [Fact]
    public void A_good_tick_ends_the_run_of_failures()
    {
        var faults = new TickFaults();
        faults.Failed(Error(), At(0));
        faults.Failed(Error(), At(20));
        string? back = faults.Succeeded(At(21));
        Assert.NotNull(back);
        Assert.Contains("2 hatalı turdan sonra", back);
        Assert.False(faults.Failing);
        // Counted from the start again: no stop 30 s after the first failure of the earlier run.
        Assert.False(faults.Failed(Error(), At(40)).GiveUp);
        // And the error is told again (it is news after a good tick).
        Assert.Null(faults.Succeeded(At(41)));
        Assert.NotNull(faults.Failed(Error(), At(42)).Log);
    }

    [Fact]
    public void Good_ticks_alone_say_nothing()
    {
        var faults = new TickFaults();
        Assert.Null(faults.Succeeded(At(0)));
        Assert.Null(faults.Succeeded(At(1)));
    }
}
