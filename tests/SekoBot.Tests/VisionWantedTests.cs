using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The important items (event items first of all) kept in mind by their place and gone back to (the user,
/// 2026-12-14: "etkinlik eşyalarını kesinlikle kaçırmamak lazım").</summary>
public class VisionWantedTests
{
    private const int W = 1558, H = 1000;

    private static BotProfile Plain() =>
        new() { SkillEverySec = [0, 0, 0, 0, 0], PullGroups = false, LeashMeters = 10, PullMaxMobs = 5, VisionPickByClick = false };

    private static VisionView View(double t, MapFix? map = null, ScreenItem[]? items = null, bool full = false, double target = 0, double hp = 1) =>
        new(new GameState(TimeSpan.FromSeconds(t), W, H, hp, 1, target, 0), [], items ?? [], null, BagFull: full, Map: map);

    private static MapFix At(double t, int x, int y) => new(x, y, TimeSpan.FromSeconds(t));

    /// <summary>An important item whose place on the ground is (x, y) on the screen.</summary>
    private static ScreenItem Precious(int x, int y, string name = "Futbol Topu") =>
        new(new Rectangle(x - 40, y + 8, 80, 16), Name: name, Important: true, Event: true);

    private static bool Note(IEnumerable<BotAction> actions, string part) => actions.Any(a => a is NoteAction n && n.Text.Contains(part));

    /// <summary>Started, its home at (0, 0) on the little map, the way the keys walk learnt (walking north).</summary>
    private static (VisionBrain Brain, double T) Walking()
    {
        var p = Plain();
        var brain = new VisionBrain(() => p);
        brain.Start(TimeSpan.FromSeconds(-10));
        brain.Tick(View(-10));
        brain.Tick(View(-5));
        double t = 1;
        for (int y = 0; t < 6 && !brain.HeadingKnown; t += 0.5, y -= 2)
            brain.Tick(View(t, At(t, 0, y)));
        Assert.True(brain.HeadingKnown);
        return (brain, t);
    }

    [Fact]
    public void An_important_item_gone_off_the_screen_is_gone_back_to_and_forgotten_once_seen_gone()
    {
        var (brain, t) = Walking();
        // Seen far up the screen while it stands at (0, 0); then off the screen (a fight carried it away a few metres).
        brain.Tick(View(t, At(t, 0, 0), [Precious(300, 150)]));
        Assert.Equal(1, brain.WantedCount);
        t += 0.5;
        var back = new List<BotAction>();
        for (double end = t + 2; t < end; t += 0.5)
            back.AddRange(brain.Tick(View(t, At(t, 0, 10))));
        Assert.True(Note(back, "yerine geri dönülüyor"));
        Assert.True(brain.Seeking);
        Assert.True(brain.Picking);
        // Nothing else started meanwhile (the bag, a trip, the C/I look wait for it).
        Assert.False(brain.Calm);
        Assert.Contains(back, a => a is KeyDownAction);
        // At its place, nothing there a while: gone.
        var there = new List<BotAction>();
        for (double end = t + 8; t < end; t += 0.5)
            there.AddRange(brain.Tick(View(t, At(t, 0, 0))));
        Assert.True(Note(there, "yerde yok"));
        Assert.Equal(0, brain.WantedCount);
        Assert.False(brain.Seeking);
    }

    [Fact]
    public void An_important_item_taken_is_forgotten()
    {
        var (brain, t) = Walking();
        var feet = new Point(W / 2, (int)Math.Round(H * VisionBrain.StandsAt));
        var all = new List<BotAction>();
        for (double end = t + 1; t < end; t += 0.25)
            all.AddRange(brain.Tick(View(t, At(t, 0, 0), [Precious(feet.X, feet.Y)])));
        Assert.Contains(all, a => a is KeyTapAction k && k.Key == Plain().Keys.Pickup);
        all.AddRange(brain.Tick(View(t, At(t, 0, 0))));
        Assert.True(Note(all, "Z ile alındı (Futbol Topu)"));
        Assert.Equal(0, brain.WantedCount);
    }

    [Fact]
    public void With_the_bag_full_it_is_kept_in_mind_but_not_walked_to()
    {
        var (brain, t) = Walking();
        brain.Tick(View(t, At(t, 0, 0), [Precious(300, 150)], full: true));
        t += 0.5;
        var acts = new List<BotAction>();
        for (double end = t + 2; t < end; t += 0.5)
            acts.AddRange(brain.Tick(View(t, At(t, 0, 10), full: true)));
        Assert.False(Note(acts, "yerine geri dönülüyor"));
        Assert.Equal(1, brain.WantedCount);
        // The bag emptied: gone for.
        for (double end = t + 2; t < end; t += 0.5)
            acts.AddRange(brain.Tick(View(t, At(t, 0, 10))));
        Assert.True(Note(acts, "yerine geri dönülüyor"));
    }

    [Fact]
    public void On_the_way_to_the_seller_an_important_item_is_taken_then_the_way_walked_on()
    {
        // The user (2026-12-14): a mob fought on the way dropped its items, the trip walked on and left them.
        var (brain, t) = Walking();
        brain.StartTrip([new Point(0, -60)], "satıcıya");
        brain.Tick(View(t, At(t, 0, 0)));
        Assert.True(brain.TripWalking);
        t += 0.25;
        var feet = new Point(W / 2, (int)Math.Round(H * VisionBrain.StandsAt));
        Keys z = Plain().Keys.Pickup;
        // A plain item on the way: walked on, not taken.
        var plain = brain.Tick(View(t, At(t, 0, -2), [new ScreenItem(new Rectangle(feet.X - 30, feet.Y + 8, 60, 16), Name: "Kara Yıkım Yayı+1")]));
        Assert.DoesNotContain(plain, a => a is KeyTapAction k && k.Key == z);
        Assert.True(brain.TripWalking);
        // An event item: taken first.
        var all = new List<BotAction>();
        for (double end = t + 1; t < end; t += 0.25)
            all.AddRange(brain.Tick(View(t, At(t, 0, -2), [Precious(feet.X, feet.Y)])));
        Assert.True(Note(all, "Yolda önemli eşya (Futbol Topu)"));
        Assert.Contains(all, a => a is KeyTapAction k && k.Key == z);
        Assert.False(brain.TripWalking);
        all.AddRange(brain.Tick(View(t, At(t, 0, -2))));
        Assert.True(Note(all, "Z ile alındı (Futbol Topu)"));
        // Then the way again, to its end.
        t += 0.25;
        for (int y = -2; y >= -60 && !brain.TripDone; y -= 4, t += 0.4)
            all.AddRange(brain.Tick(View(t, At(t, 0, y))));
        Assert.True(brain.TripDone);
        Assert.False(brain.TripFailed);
    }

    [Fact]
    public void Right_by_an_item_the_key_is_pressed_again_soon()
    {
        var (brain, t) = Walking();
        var feet = new Point(W / 2, (int)Math.Round(H * VisionBrain.StandsAt));
        // A plain item 25 px off: pressed, and again a quarter second later (it walked past it waiting 0.4 s).
        var item = new ScreenItem(new Rectangle(feet.X + 25 - 30, feet.Y + 8, 60, 16), Name: "Kara Yıkım Yayı+1");
        var first = brain.Tick(View(t, At(t, 0, 0), [item]));
        var second = brain.Tick(View(t + 0.25, At(t + 0.25, 0, 0), [item]));
        Keys z = Plain().Keys.Pickup;
        Assert.Contains(first, a => a is KeyTapAction k && k.Key == z);
        Assert.Contains(second, a => a is KeyTapAction k && k.Key == z);
    }
}
