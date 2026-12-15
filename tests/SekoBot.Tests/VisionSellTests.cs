using SekoBot.Bot;
using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Vision;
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

    [Fact]
    public void Potions_running_low_are_bought_by_the_biggest_pack_not_overshooting_and_counted_again()
    {
        var p = new BotProfile();
        var said = new List<string>();
        int counted = 0;
        int? left = 30;
        var sell = new VisionSell(() => p, said.Add, _ => null, (_, _, _) => false, (_, _, _, _) => { }, new bool[] { false, true, true, true },
            potionNeeds: () => [(PotionKind.Hp, 0, 30, 100)], pageSeen: (_, _) => counted++, potionsLeft: _ => left);
        using var shop = ScreenWindowTests.Screen(("satici-dukkan-2.png", 0, 0));
        var all = new List<BotAction>();
        sell.Start(TimeSpan.Zero);
        for (double t = 0; t < 20 && sell.Active; t += 0.25)
        {
            var acts = sell.Tick(shop, TimeSpan.FromSeconds(t));
            all.AddRange(acts);
            if (acts.Any(a => a is ClickAction { Right: true }))
                left += 20;
            // Counted again after buying (the shop's X clicked first: open, the potions are greyed), then done.
            if (said.Any(s => s.Contains("alındı")))
                break;
        }
        // 30 of 100: four packs of 20 (200 would overshoot), the small red ones (row 1, column 7: ~ (664, 191)).
        var buys = all.OfType<ClickAction>().Where(c => c.Right).ToList();
        Assert.Equal(4, buys.Count);
        Assert.All(buys, b => Assert.InRange(b.Client.X, 655, 675));
        Assert.All(buys, b => Assert.InRange(b.Client.Y, 180, 200));
        // The page counted when selling and again after buying, the shop closed by its X before that.
        Assert.True(counted >= 2);
        Assert.Contains(all.OfType<ClickAction>(), c => Math.Abs(c.Client.X - 700) <= 5 && Math.Abs(c.Client.Y - 136) <= 5);
        Assert.Contains(said, s => s.Contains("80 can (HP) iksiri alındı; şimdi 110"));
    }

    [Fact]
    public void Potions_still_short_after_the_count_are_bought_again()
    {
        var p = new BotProfile();
        var said = new List<string>();
        int? left = 30;
        var sell = new VisionSell(() => p, said.Add, _ => null, (_, _, _) => false, (_, _, _, _) => { }, new bool[] { false, true, true, true },
            potionNeeds: () => left < 100 ? [(PotionKind.Hp, 0, left!.Value, 100)] : [], potionsLeft: _ => left);
        using var shop = ScreenWindowTests.Screen(("satici-dukkan-2.png", 0, 0));
        sell.Start(TimeSpan.Zero);
        for (double t = 0; t < 60 && sell.Active; t += 0.25)
        {
            var acts = sell.Tick(shop, TimeSpan.FromSeconds(t));
            // Each pack bought gives only 10 (one taken short): still under 100 after the count.
            if (acts.Any(a => a is ClickAction { Right: true }))
                left += 10;
            if (said.Count(s => s.Contains("alındı;")) >= 2)
                break;
        }
        Assert.Contains(said, s => s.Contains("hâlâ eksik"));
        Assert.True(said.Count(s => s.Contains("alınıyor:")) >= 2, string.Join(" / ", said));
    }

    [Fact]
    public void Potions_not_counted_are_counted_with_the_shop_closed_then_bought()
    {
        // 2026-12-15 09:21: the number not known at the shop, nothing bought and nothing said.
        var p = new BotProfile();
        var said = new List<string>();
        int? left = null;
        var sell = new VisionSell(() => p, said.Add, _ => null, (_, _, _) => false, (_, _, _, _) => { }, new bool[] { false, true, true, true },
            potionNeeds: () => left is int n && n < 100 ? [(PotionKind.Hp, 0, n, 100)] : [],
            // Counted only once the shop is closed (open, the potions are greyed).
            pageSeen: (_, _) => { if (said.Any(s => s.Contains("bilinmiyor"))) left ??= 30; },
            potionsLeft: _ => left, potionsUnknown: () => left == null);
        using var shop = ScreenWindowTests.Screen(("satici-dukkan-2.png", 0, 0));
        var all = new List<BotAction>();
        sell.Start(TimeSpan.Zero);
        for (double t = 0; t < 60 && sell.Active; t += 0.25)
        {
            all.AddRange(sell.Tick(shop, TimeSpan.FromSeconds(t)));
            if (said.Any(s => s.Contains("alınıyor:")))
                break;
        }
        Assert.Contains(said, s => s.Contains("bilinmiyor"));
        Assert.Contains(said, s => s.Contains("30 var, 100 olacak"));
    }
}
