using SekoBot.Bot;
using SekoBot.Capture;
using SekoBot.Config;
using Xunit;

namespace SekoBot.Tests;

/// <summary>Selling at the market NPC by the picture.</summary>
public class VisionSellTests
{
    [Fact]
    public void The_shop_seen_a_pixel_off_is_used_and_every_window_closed_at_the_end()
    {
        // Seen live: the shop open (the inventory beside it) a pixel off: taken as not open, the windows left open.
        var p = new BotProfile();
        var said = new List<string>();
        var sell = new VisionSell(() => p, said.Add, _ => null, (_, _, _) => false, (_, _, _, _) => { }, new bool[4]);
        using var frame = ScreenWindowTests.Screen(("satici-dukkan-2.png", 0, 0));
        var all = new List<BotAction>();
        sell.Start(TimeSpan.Zero);
        for (double t = 0; t < 30 && sell.Active; t += 0.25)
            all.AddRange(sell.Tick(frame, TimeSpan.FromSeconds(t)));
        Assert.False(sell.Active);
        Assert.True(sell.ShopOpened, string.Join(" / ", said));
        // Nothing of the bot's to sell: no item right-clicked; the shop closed by its X, the inventory by its key.
        Assert.DoesNotContain(all, a => a is ClickAction { Right: true });
        Assert.Contains(all, a => a is ClickAction c && Math.Abs(c.Client.X - 700) <= 5 && Math.Abs(c.Client.Y - 136) <= 5);
        Assert.Contains(all, a => a is KeyTapAction k && k.Key == p.Keys.Inventory);
    }
}
