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
        using var shop = ScreenWindowTests.Screen(("satici-dukkan-2.png", 0, 0));
        using var bag = ScreenWindowTests.Screen(("envanter-penceresi.png", 1150, 150));
        using var none = ScreenWindowTests.Screen(("buyuk-harita-4.png", 0, 0));
        var frame = shop;
        var all = new List<BotAction>();
        sell.Start(TimeSpan.Zero);
        for (double t = 0; t < 30 && sell.Active; t += 0.25)
        {
            var acts = sell.Tick(frame, TimeSpan.FromSeconds(t));
            all.AddRange(acts);
            // The game: the shop's X closes the shop (the inventory stays); the I key closes the inventory.
            if (acts.Any(a => a is ClickAction c && Math.Abs(c.Client.X - 700) <= 5 && Math.Abs(c.Client.Y - 136) <= 5))
                frame = bag;
            if (frame == bag && acts.Any(a => a is KeyTapAction k && k.Key == p.Keys.Inventory))
                frame = none;
        }
        Assert.False(sell.Active);
        Assert.True(sell.ShopOpened, string.Join(" / ", said));
        // Nothing of the bot's to sell: no item right-clicked; the shop closed by its X, the inventory by its key,
        // never Esc (one too many opened the game's Esc menu).
        Assert.DoesNotContain(all, a => a is ClickAction { Right: true });
        Assert.Same(none, frame);
        Assert.DoesNotContain(all, a => a is KeyTapAction k && k.Key == p.Keys.CloseWindow);
    }
}
