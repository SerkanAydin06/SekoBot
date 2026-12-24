using SekoBot.Bot;
using SekoBot.Memory;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class DayItemsTests
{
    private static readonly DateTime Noon = new(2026, 5, 4, 12, 0, 0);

    private static string NewFolder() => Directory.CreateTempSubdirectory("gun-").FullName;

    [Fact]
    public void Counts_the_day_without_what_was_thrown_and_goes_on_after_a_restart()
    {
        string path = Path.Combine(NewFolder(), "g.json");
        var items = new DayItems(path);
        items.Note("Ali", 90001, 3, Noon);
        items.Note("Ali", 90001, -1, Noon);
        items.Note("Ali", 90002, 1, Noon);
        items.Note("Ali", 90002, -1, Noon);
        items.Save(Noon, force: true);
        var again = new DayItems(path);
        again.Note("Ali", 90001, 5, Noon.AddHours(1));
        var got = again.Today("Ali", Noon.AddHours(1))!;
        Assert.Equal(7, got.Items[90001]);
        Assert.False(got.Items.ContainsKey(90002));
    }

    [Fact]
    public void A_new_day_and_another_character_start_at_nothing()
    {
        var items = new DayItems(Path.Combine(NewFolder(), "g.json"));
        items.Note("Ali", 90001, 3, Noon);
        Assert.Null(items.Today("Veli", Noon));
        Assert.Equal(3, items.Today("Ali", Noon)!.Items[90001]);
        Assert.Null(items.Today("Ali", Noon.AddDays(1)));
    }

    [Fact]
    public void The_keeper_adds_up_the_days_asked_for()
    {
        string folder = NewFolder();
        DayItems.Took(folder, "Ali", new(Noon.Date, new() { [90001] = 2 }));
        DayItems.Took(folder, "Ali", new(Noon.Date, new() { [90001] = 4 }));
        DayItems.Took(folder, "Ali", new(Noon.Date.AddDays(1), new() { [90001] = 1, [90002] = 1 }));
        var days = DayItems.All(folder)["Ali"];
        Assert.Equal(4, DayItems.Within(days, Noon.Date, Noon.Date.AddDays(1))[90001]);
        Assert.Equal(5, DayItems.Within(days, Noon.Date, Noon.Date.AddDays(2))[90001]);
        DayItems.Took(folder, "Ali", new(Noon.Date.AddDays(200), new() { [90001] = 1 }));
        Assert.Single(DayItems.All(folder)["Ali"]);
    }

    [Fact]
    public void An_item_of_no_market_still_has_its_card()
    {
        var facts = ItemFacts.Of("Hiç Olmayan Eşya", "", null, [], new Dictionary<int, MobKind>(), []);
        Assert.False(facts.MarketRead);
        Assert.Empty(facts.Sales);
        Assert.Empty(facts.From);
        Assert.Empty(facts.Held);
    }

    [Fact]
    public void Levels_are_told_when_they_rise()
    {
        GrowthHour Hour(int h, int level) => new() { At = Noon.AddHours(h), Level = level };
        var rises = InsightForm.Rises([Hour(0, 0), Hour(1, 40), Hour(2, 40), Hour(3, 41), Hour(4, 0), Hour(5, 41), Hour(6, 42)]).ToList();
        Assert.Equal([41, 42], rises.Select(r => r.Level));
    }
}
