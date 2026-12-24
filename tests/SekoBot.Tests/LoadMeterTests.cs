using SekoBot.Bot;
using SekoBot.Capture;
using Xunit;

namespace SekoBot.Tests;

public class LoadMeterTests
{
    [Fact]
    public void ThreadsAreToldByTheirNames()
    {
        var before = ThreadShare.Now();
        Assert.NotEmpty(before);
        bool stop = false;
        var busy = new Thread(() => { while (!Volatile.Read(ref stop)) { } }) { Name = "deneme-isi", IsBackground = true };
        busy.Start();
        Thread.Sleep(300);
        string line = ThreadShare.Line(before, TimeSpan.FromSeconds(0.3));
        Volatile.Write(ref stop, true);
        Assert.Contains("deneme-isi", line);
        Assert.Equal("a (2) 30, b 10", ThreadShare.Line([("a", TimeSpan.FromMilliseconds(20)), ("a", TimeSpan.FromMilliseconds(40)), ("b", TimeSpan.FromMilliseconds(20)), ("c", TimeSpan.Zero)], TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void Tells_the_share_of_the_whole_computer()
    {
        string line = LoadMeter.Line(0.2, 210, 1.0, 1800, 2, 3000, 4000, [("tarayici", 0.5), ("bos", 0.001)], 6, 20, 2);
        Assert.Contains("PARDUS işlemci %10", line);
        Assert.Contains("oyun işlemci %50", line);
        Assert.Contains("%75 dolu", line);
        Assert.Contains("tarayici %25", line);
        Assert.DoesNotContain("bos", line);
    }

    [Fact]
    public void Tells_after_three_minutes_then_every_half_hour()
    {
        var meter = new LoadMeter(-1);
        int told = 0;
        for (int s = 0; s <= 3600; s += 10)
            if (meter.Tick(TimeSpan.FromSeconds(s), TimeSpan.FromMilliseconds(5), s % 30 == 0) != null)
                told++;
        Assert.Equal(2, told);
    }

    [Fact]
    public void Tells_which_jobs_take_the_time()
    {
        var jobs = new List<(string, TimeSpan, long)> { ("bellek", TimeSpan.FromSeconds(6), 200L << 20), ("panel", TimeSpan.FromSeconds(1.5), 0), ("bos", TimeSpan.FromMilliseconds(3), 0) };
        Assert.Equal("bellek 60/2, panel 15/0", WorkShare.Line(jobs, TimeSpan.FromSeconds(100)));
        Assert.Equal("", WorkShare.Line(jobs, TimeSpan.Zero));
    }

    [Fact]
    public void A_frame_without_its_picture_says_so()
    {
        using var blind = Frame.Blind(800, 600, 3);
        Assert.False(blind.HasPixels);
        Assert.Equal((800, 600), (blind.Width, blind.Height));
        using var seen = Frame.Rent(8, 6, 4);
        Assert.True(seen.HasPixels);
        using var copy = seen.Clone();
        Assert.True(copy.HasPixels);
    }
}
