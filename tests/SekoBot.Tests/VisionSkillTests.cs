using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The buffs kept on and the skills used (the user, 2026-12-14: "her ne olursa olsun buff ve canı basmamız
/// lazım … skilleri de olabildiğince kullanabilmemiz lazım").</summary>
public class VisionSkillTests
{
    private const int W = 1558, H = 1000;

    private static BotProfile Plain() =>
        new() { SkillEverySec = [0, 0, 0, 0, 0], PullGroups = false, LeashMeters = 0, VisionPickByClick = false };

    private static float[] Icon(int seed)
    {
        var r = new Random(seed);
        return Enumerable.Range(0, 196).Select(_ => (float)r.Next(256)).ToArray();
    }

    /// <summary>Buff icons seen in the game (the row's places as read): three of another character's, this one's.</summary>
    private static readonly float[][] Icons = LoadIcons();
    private static float[][] LoadIcons()
    {
        using var three = ScreenWindowTests.Screen(("buff-satiri.png", 0, 0));
        using var mine = ScreenWindowTests.Screen(("buff-satiri-cerceve.png", 0, 0));
        var a = ScreenBuffRow.Read(three);
        return [a[0]!, a[1]!, a[2]!, ScreenBuffRow.Read(mine)[0]!];
    }

    /// <summary>The row at the top left: the ground behind it (one look of it per <paramref name="scene"/>), with icons
    /// (of <see cref="Icons"/>) at the first places.</summary>
    private static float[]?[] Row(int scene, params int[] icons)
    {
        var row = new float[]?[ScreenBuffRow.Places];
        int wide = ScreenBuffRow.Wide;
        for (int k = 0; k < row.Length; k++)
        {
            var r = new Random(scene * 100 + k);
            row[k] = k < icons.Length ? (float[])Icons[icons[k]].Clone()
                : Enumerable.Range(0, wide * wide).Select(_ => (float)(40 + r.Next(40))).ToArray();
        }
        return row;
    }

    private static VisionView View(double t, ScreenSlot slot, float[]?[] row, double hp = 1, ScreenMob[]? mobs = null) =>
        new(new GameState(TimeSpan.FromSeconds(t), W, H, hp, 1, 0, 0), mobs ?? [], [], null, Skills: [slot], BuffRow: row);

    private static bool Pressed(IEnumerable<BotAction> actions, Keys key) => actions.Any(a => a is KeyTapAction k && k.Key == key);
    private static bool Note(IEnumerable<BotAction> actions, string part) => actions.Any(a => a is NoteAction n && n.Text.Contains(part));

    private static (VisionBrain Brain, BotProfile P) Started(VisionSkillBook book)
    {
        var p = Plain();
        var brain = new VisionBrain(() => p) { SkillBook = book };
        brain.Start(TimeSpan.FromSeconds(-10));
        brain.Tick(View(-10, new ScreenSlot(true, false, null, null), Row(1)));
        brain.Tick(View(-5, new ScreenSlot(true, false, null, null), Row(1)));
        return (brain, p);
    }

    [Fact]
    public void The_buff_row_s_icons_are_told_apart_and_found_again()
    {
        // Three buffs on (another character): each its own picture, found where it is.
        using var three = ScreenWindowTests.Screen(("buff-satiri.png", 0, 0));
        var row = ScreenBuffRow.Read(three);
        var pics = row.Take(3).Select(c => ScreenBuffRow.Picture(c!)).ToList();
        for (int a = 0; a < 3; a++)
        {
            Assert.True(ScreenBuffRow.Shows(row, pics[a]));
            for (int b = a + 1; b < 3; b++)
                Assert.True(ScreenBuffRow.Like(pics[a], pics[b]) < 0.6, $"{a}-{b}: {ScreenBuffRow.Like(pics[a], pics[b]):0.00}");
        }
        // This character's buff (2026-12-14): found over the farm's ground; not on the way, the buff off.
        using var on = ScreenWindowTests.Screen(("buff-satiri-cerceve.png", 0, 0));
        using var off = ScreenWindowTests.Screen(("buff-satiri-bos.png", 0, 0));
        var mine = ScreenBuffRow.Picture(ScreenBuffRow.Read(on)[0]!);
        Assert.True(ScreenBuffRow.Shows(ScreenBuffRow.Read(on), mine));
        Assert.False(ScreenBuffRow.Shows(ScreenBuffRow.Read(off), mine));
        // Each icon's frame told from the ground behind (a single changed place taken for a new icon on the way).
        foreach (var icon in Icons)
            Assert.True(ScreenBuffRow.IconLike(icon) >= ScreenBuffRow.IconAt);
        foreach (var ground in ScreenBuffRow.Read(off).Concat(ScreenBuffRow.Read(on).Skip(1)).Concat(row.Skip(3)))
            Assert.True(ScreenBuffRow.IconLike(ground!) < ScreenBuffRow.IconAt);
        // The same buff was the third one there (the same gold icon): found.
        Assert.True(ScreenBuffRow.Best(row, mine) >= ScreenBuffRow.ShowsAt);
    }

    [Fact]
    public void A_skill_taken_for_an_attack_is_known_for_a_buff_by_its_icon_coming_up_then_kept_on()
    {
        // F1 kept as an attack skill (its picture in the bar not like the one in the row).
        var book = new VisionSkillBook();
        var f1 = Icon(1);
        book.Learn(f1, VisionBrain.SkillKind.Attack);
        var (brain, p) = Started(book);
        Keys key = p.Keys.Skills[0];
        var ready = new ScreenSlot(true, true, false, f1);
        var waiting = new ScreenSlot(true, false, false, f1);
        // Hit among three mobs by its feet: pressed.
        ScreenMob[] crowd = [new(new Rectangle(700, 470, 80, 12), new Point(740, 520)), new(new Rectangle(800, 470, 80, 12), new Point(840, 530)),
            new(new Rectangle(760, 560, 80, 12), new Point(800, 560))];
        double t = 0, hp = 1;
        var all = new List<BotAction>();
        for (; t < 3 && !Pressed(all, key); t += 0.25, hp -= 0.03)
            all.AddRange(brain.Tick(View(t, ready, Row(1), hp, crowd)));
        Assert.True(Pressed(all, key));
        Assert.Equal(VisionBrain.SkillKind.Attack, brain.KindOf(0));
        // Its icon comes up in the row half a second on (standing: the ground behind the row the same).
        var after = new List<BotAction>();
        for (double end = t + 3; t < end; t += 0.25)
            after.AddRange(brain.Tick(View(t, waiting, Row(1, 3), hp, crowd)));
        Assert.Equal(VisionBrain.SkillKind.Buff, brain.KindOf(0));
        Assert.True(brain.BuffPictureKnown(0));
        Assert.True(Note(after, "bir buff (basınca sol üstte simgesi çıktı; önce saldırı skili sanılıyordu)"));
        // Known again the same on the next start (the book).
        Assert.NotNull(book.FindRow(f1));
        // Ready again with its icon still on: not pressed, nothing round.
        var kept = new List<BotAction>();
        for (double end = t + 3; t < end; t += 0.25)
            kept.AddRange(brain.Tick(View(t, ready, Row(1, 3))));
        Assert.False(Pressed(kept, key));
        // The icon gone: pressed at once (no mob round: a buff is kept on whatever).
        var gone = brain.Tick(View(t, ready, Row(1)));
        Assert.True(Pressed(gone, key));
    }

    [Fact]
    public void Walking_the_row_changes_all_over_and_nothing_is_learned()
    {
        var book = new VisionSkillBook();
        var f1 = Icon(2);
        book.Learn(f1, VisionBrain.SkillKind.Buff);
        var (brain, p) = Started(book);
        Keys key = p.Keys.Skills[0];
        var all = new List<BotAction>();
        double t = 0;
        // The buff's own picture not known yet: pressed whenever it can be (cast anew).
        for (; t < 2 && !Pressed(all, key); t += 0.25)
            all.AddRange(brain.Tick(View(t, new ScreenSlot(true, true, false, f1), Row(10 + (int)(t * 4)))));
        Assert.True(Pressed(all, key));
        // Walking: the ground behind each place another each look.
        for (double end = t + 4; t < end; t += 0.25)
            brain.Tick(View(t, new ScreenSlot(true, false, false, f1), Row(100 + (int)(t * 4), 3)));
        Assert.False(brain.BuffPictureKnown(0));
    }

    [Fact]
    public void The_potions_are_drunk_when_the_engine_has_the_tick_and_not_twice()
    {
        var p = Plain();
        var brain = new VisionBrain(() => p);
        brain.Start(TimeSpan.FromSeconds(-10));
        brain.Tick(View(-10, new ScreenSlot(false, false, null), Row(1)));
        // The engine busy (the bag looked at): the HP under the limit, the potion pressed all the same.
        var guard = brain.PotionGuard(TimeSpan.FromSeconds(1), 0.4, 1);
        Assert.True(Pressed(guard, p.Keys.HpPotion));
        // The brain's own tick a moment later: not pressed again before the potion's gap.
        var tick = brain.Tick(View(1.1, new ScreenSlot(false, false, null), Row(1), hp: 0.4));
        Assert.False(Pressed(tick, p.Keys.HpPotion));
        // Dead (the bar empty): nothing.
        Assert.Empty(brain.PotionGuard(TimeSpan.FromSeconds(5), 0, 1));
    }
}
