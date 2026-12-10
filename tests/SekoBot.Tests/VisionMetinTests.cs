using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>Metin stones: told from the mobs by their red name, gone to first and hit till they break.</summary>
public class VisionMetinTests
{
    private const int W = 1558, H = 1000;

    private static BotProfile Profile(MetinMode metins, bool pull = false) =>
        new() { SkillEverySec = [0, 0, 0, 0, 0], PullGroups = pull, VisionPickByClick = false, Metins = metins };

    private static VisionBrain Started(BotProfile p)
    {
        var brain = new VisionBrain(() => p);
        brain.Start(TimeSpan.FromSeconds(-10));
        brain.Tick(View(-10));
        brain.Tick(View(-5));
        return brain;
    }

    private static VisionView View(double t, double target = 0, ScreenMob[]? mobs = null, ScreenItem[]? items = null) =>
        new(new GameState(TimeSpan.FromSeconds(t), W, H, 1, 1, target, 0), mobs ?? [], items ?? [], 1.0);

    private static ScreenItem Item(int x, int y, string name, bool important = false, bool ev = false) =>
        new(new Rectangle(x - 20, y, 40, 14), Name: name, Important: important || ev, Event: ev);

    private static ScreenMob Mob(int x, int y, bool metin = false) => new(new Rectangle(x - 40, y - 40, 80, 12), new Point(x, y), metin);

    private static List<BotAction> Run(VisionBrain brain, double from, double to, Func<double, VisionView> view)
    {
        var all = new List<BotAction>();
        for (double t = from; t < to; t += 0.5)
            all.AddRange(brain.Tick(view(t)));
        return all;
    }

    private static bool Down(IEnumerable<BotAction> actions, Keys key) => actions.Any(a => a is KeyDownAction d && d.Key == key);

    [Fact]
    public void A_metin_stone_is_gone_to_before_a_nearer_mob()
    {
        var p = Profile(MetinMode.Prefer);
        var brain = Started(p);
        var seen = Run(brain, 0, 2, t => View(t, mobs: [Mob(950, 520), Mob(480, 520, metin: true)]));
        Assert.True(Down(seen, p.Keys.MoveLeft));
        Assert.False(Down(seen, p.Keys.MoveRight));
        Assert.Contains(seen.OfType<NoteAction>(), n => n.Text.Contains("Metin taşı görüldü"));
    }

    [Fact]
    public void Next_to_the_stone_it_is_hit_while_mobs_stand_round()
    {
        var p = Profile(MetinMode.Prefer);
        var brain = Started(p);
        // The stone next to the character, a mob nearer still: the stone stays the one hit.
        var seen = Run(brain, 0, 6, t => View(t, target: 0.9 - t * 0.01, mobs: [Mob(790, 560), Mob(830, 560, metin: true), Mob(700, 470)]));
        Assert.True(Down(seen, p.Keys.Attack));
        Assert.Single(seen.OfType<NoteAction>(), n => n.Text.Contains("Metin taşı görüldü"));
    }

    [Fact]
    public void With_a_stone_seen_no_group_is_gathered()
    {
        var p = Profile(MetinMode.Prefer, pull: true);
        var brain = Started(p);
        var seen = Run(brain, 0, 4, t => View(t, mobs: [Mob(950, 520), Mob(900, 600), Mob(1000, 450), Mob(480, 520, metin: true)]));
        Assert.DoesNotContain(seen.OfType<NoteAction>(), n => n.Text.Contains("toplanıyor"));
        Assert.True(Down(seen, p.Keys.MoveLeft));
        // Without the stone the group is gathered as before.
        var other = Started(p);
        var before = Run(other, 0, 4, t => View(t, mobs: [Mob(950, 520), Mob(900, 600), Mob(1000, 450)]));
        Assert.Contains(before.OfType<NoteAction>(), n => n.Text.Contains("toplanıyor"));
    }

    [Fact]
    public void Set_to_skip_a_stone_is_never_gone_to()
    {
        var p = Profile(MetinMode.Skip);
        var brain = Started(p);
        var seen = Run(brain, 0, 4, t => View(t, mobs: [Mob(480, 520, metin: true)]));
        Assert.False(Down(seen, p.Keys.MoveLeft));
        Assert.False(Down(seen, p.Keys.Attack));
    }

    [Fact]
    public void Set_as_any_mob_the_nearer_one_is_gone_to()
    {
        var p = Profile(MetinMode.Normal);
        var brain = Started(p);
        var seen = Run(brain, 0, 2, t => View(t, mobs: [Mob(950, 520), Mob(480, 520, metin: true)]));
        Assert.True(Down(seen, p.Keys.MoveRight));
        Assert.False(Down(seen, p.Keys.MoveLeft));
    }

    [Fact]
    public void Breaking_a_stone_only_event_items_are_taken()
    {
        var p = Profile(MetinMode.Prefer);
        ScreenMob[] mobs = [Mob(1100, 520, metin: true)];
        // Yang and a valuable item lying by: the stone first.
        var brain = Started(p);
        var seen = Run(brain, 0, 3, t => View(t, mobs: mobs, items: [Item(620, 520, "Yang"), Item(560, 560, "Altın Define Sandığı", important: true)]));
        Assert.True(Down(seen, p.Keys.MoveRight));
        Assert.False(Down(seen, p.Keys.MoveLeft));
        // An event item: taken first.
        var other = Started(p);
        var taking = Run(other, 0, 3, t => View(t, mobs: mobs, items: [Item(620, 520, "Ay Özütü (K)", ev: true)]));
        Assert.True(Down(taking, p.Keys.MoveLeft));
    }

    [Theory]
    [InlineData("Üzüntü Metn", true)]
    [InlineData("UZUntU Metn", true)]
    [InlineData("Savaş Metini", true)]
    [InlineData("Uzuna Metn", true)]
    [InlineData("Aç Mavi Kurt", false)]
    [InlineData("Yaban Domuzu", false)]
    [InlineData("", false)]
    public void A_stone_is_told_by_its_name_as_read(string read, bool metin) => Assert.Equal(metin, ScreenMobNames.IsMetin(read));

    [Fact]
    public async Task The_stones_red_name_is_read_from_the_screen()
    {
        // Only with the Turkish reader (the game's own): some build machines have none.
        if (!ChatText.Available || ChatText.Engine?.RecognizerLanguage.LanguageTag.StartsWith("tr") != true)
            return;
        var frame = ScreenWindowTests.Screen(("metin-adi.png", 660, 770));
        var mob = Assert.Single(ScreenMobs.Find(frame));
        string name = await ScreenMobNames.Read(ScreenMobNames.Cut(frame, mob.Label));
        Assert.True(ScreenMobNames.IsMetin(name), name);
    }
}
