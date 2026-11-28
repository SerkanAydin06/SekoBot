using System.Drawing;
using SekoBot.Bot;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class MapNamesTests
{
    [Fact]
    public void First_villages_go_by_their_names_unknown_maps_by_their_code()
    {
        Assert.Equal("Pyungmoo", MapNames.Name("c2"));
        Assert.Equal("Mavi", MapNames.Kingdom("c2"));
        Assert.Equal("Yongan (Kırmızı · a2)", MapNames.Full("a2"));
        Assert.Equal("Joan", MapNames.Name("b2"));
        Assert.Equal("c5", MapNames.Full("c5"));
        Assert.Equal("", MapNames.Kingdom("c5"));
    }

    [Fact]
    public void The_live_map_view_stays_over_the_map()
    {
        var map = new RectangleF(0, 0, 1000, 2000);
        Assert.Equal((1000d, 0d), LiveMap.KeepOnMap((99_999, -5_000), map, (10, 10), 300));
        Assert.Equal((400d, 900d), LiveMap.KeepOnMap((400, 900), map, (10, 10), 300));
        // Map size not known: near the character.
        Assert.Equal((310d, -290d), LiveMap.KeepOnMap((99_999, -5_000), null, (10, 10), 300));
    }
}
