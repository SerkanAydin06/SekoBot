using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

public class MapEventsTests
{
    private static readonly DateTime T = new(2026, 12, 24, 15, 0, 0);

    [Fact]
    public void Stuck_at_the_same_place_is_counted_once_a_minute()
    {
        var e = new MapEvents();
        e.Stuck("c2", 1000, 1000, T);
        e.Stuck("c2", 1050, 1000, T.AddSeconds(5));
        Assert.Equal(1, Assert.Single(e.On("c2", T)).Times);
        e.Stuck("c2", 1050, 1000, T.AddMinutes(3));
        Assert.Equal(2, Assert.Single(e.On("c2", T.AddMinutes(3))).Times);
        e.Stuck("c2", 5000, 1000, T.AddMinutes(4));
        e.Stuck("c3", 1000, 1000, T.AddMinutes(4));
        Assert.Equal(2, e.On("c2", T.AddMinutes(4)).Count);
    }

    [Fact]
    public void An_item_left_lying_and_got_after_all_is_got()
    {
        var e = new MapEvents();
        e.Item("c2", 0, 0, "Büyük Balta+0", true, T);
        e.Item("c2", 50, 0, "Büyük Balta+0", false, T.AddMinutes(2));
        Assert.False(Assert.Single(e.On("c2", T.AddMinutes(2))).Missed);
        // Another one of its kind there, later: a second.
        e.Item("c2", 50, 0, "Büyük Balta+0", false, T.AddMinutes(20));
        Assert.Equal(2, e.On("c2", T.AddMinutes(20)).Count);
    }

    [Fact]
    public void Only_the_last_day_is_kept_and_near_ones_are_grouped_by_kind()
    {
        var e = new MapEvents();
        e.Died("c2", 0, 0, "5 mob birden saldırdı", T.AddHours(-30));
        e.Died("c2", 0, 0, "5 mob birden saldırdı", T.AddHours(-1));
        e.Item("c2", 100, 0, "Çorap", false, T);
        e.Item("c2", 200, 0, "Çorap", false, T.AddSeconds(5));
        var on = e.On("c2", T.AddMinutes(1));
        Assert.Equal(3, on.Count);
        Assert.Equal([1, 2], MapEvents.Groups(on, 500).Select(g => g.Count).Order());
    }

    [Fact]
    public void The_file_keeps_them()
    {
        string path = Path.Combine(Path.GetTempPath(), "olay-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            new MapEvents(path).Died("c2", 10, 20, "x", DateTime.Now);
            for (int i = 0; i < 100 && !File.Exists(path); i++)
                Thread.Sleep(50);
            Assert.True(SpinWait.SpinUntil(() => new MapEvents(path).On("c2", DateTime.Now).Count == 1, 5000));
        }
        finally { File.Delete(path); File.Delete(path + ".lock"); }
    }
}
