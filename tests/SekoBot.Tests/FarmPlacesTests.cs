using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

public class FarmPlacesTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 20, 0, 0);

    [Fact]
    public void Earnings_go_to_the_place_the_bot_is_at()
    {
        var growth = new Growth();
        PlaceNote bears = new("c2", 100, 200, "Ayı"), tigers = new("c2", 300, 200, "Kaplan");
        growth.Note(new GrowthMark(Now, 60, 500, 1000, 100, 1, 50), true, 30, bears);          // the run before: where it was isn't known
        Assert.Empty(growth.Places);
        growth.Note(new GrowthMark(Now.AddMinutes(60), 120, 1400, 5000, 300, 1, 170), true, 30, bears);
        growth.Note(new GrowthMark(Now.AddMinutes(90), 150, 1500, 5500, 350, 2, 200), true, 30, bears with { X = 110, Mobs = "" }); // set anew beside
        growth.Note(new GrowthMark(Now.AddMinutes(120), 180, 1600, 5600, 360, 2, 210), true, 30, tigers);
        Assert.Equal(2, growth.Places.Count);
        var first = growth.Places[0];
        Assert.Equal((1000, 4500L, 1, 150, 90.0, "Ayı"), (first.Kills, first.Exp, first.Deaths, first.Potions, first.Farm, first.Mobs));
        // An older PARDUS tells no potions: not counted, not as none drunk either.
        growth.Note(new GrowthMark(Now.AddMinutes(150), 210, 1700, 5700, 370, 2), true, 30, tigers);
        Assert.Equal((10, 30.0, 60.0), (growth.Places[1].Potions, growth.Places[1].PotionMinutes, growth.Places[1].Farm));
    }

    [Fact]
    public void The_same_place_of_two_characters_is_one_row()
    {
        PlaceDay Day(int x, double farm, long exp, int potions) => new() { Day = Now.Date, Map = "c2", X = x, Y = 200, Farm = farm, Exp = exp, Potions = potions, PotionMinutes = farm, Level = 30, Mobs = "Ayı" };
        var places = FarmPlaces.Of([("Ali", [Day(100, 120, 2000, 100)]), ("Veli", [Day(110, 60, 4000, 200), Day(400, 10, 900, 0)]),
            ("Eski", [new PlaceDay { Day = Now.Date.AddDays(-20), Map = "c2", X = 100, Y = 200, Farm = 600 }])], Now.Date.AddDays(-6));
        Assert.Equal(2, places.Count);
        Assert.Equal((2000.0, 100.0), (places[0].All.ExpHour!.Value, places[0].All.PotionHour!.Value));
        Assert.Equal(["Ali", "Veli"], places[0].Who.Select(w => w.Name));
        Assert.Null(places[1].All.ExpHour); // ten minutes say nothing
        Assert.Equal("Ayı, Kaplan", FarmPlaces.Most(["Kaplan", "Ayı", "Ayı", "", "Kurt", "Kaplan"]));
    }
}
