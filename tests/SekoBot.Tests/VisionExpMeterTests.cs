using SekoBot.Bot;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The EXP earned by the character window read once a minute, a level gained between two looks too.</summary>
public class VisionExpMeterTests
{
    private static readonly DateTime T0 = new(2026, 12, 7, 0, 0, 0);

    [Fact]
    public void The_exp_is_added_up_and_an_hours_pace_given()
    {
        var m = new VisionExpMeter();
        Assert.Null(m.Add(new CharacterSheet("HaViTi", 17, 318_844, 187_046), T0));
        Assert.Equal(46_747, m.Add(new CharacterSheet("HaViTi", 17, 365_591, 140_299), T0.AddMinutes(1))!.Value.Gained);
        m.Add(new CharacterSheet("HaViTi", 17, 384_686, 121_204), T0.AddMinutes(2));
        Assert.Equal(65_842, m.Gained);
        Assert.Equal(65_842 * 30, m.PerHour!.Value, 0);
        Assert.NotNull(m.ToLevel);
    }

    [Fact]
    public void A_level_gained_counts_what_was_still_needed_and_the_new_levels_exp()
    {
        var m = new VisionExpMeter();
        m.Add(new CharacterSheet("HaViTi", 17, 500_000, 5_890), T0);
        var step = m.Add(new CharacterSheet("HaViTi", 18, 10_000, 590_000), T0.AddMinutes(1))!.Value;
        Assert.True(step.LevelUp);
        Assert.Equal(15_890, step.Gained);
        Assert.Equal(1, m.LevelsGained);
        m.Add(new CharacterSheet("HaViTi", 18, 30_000, 570_000), T0.AddMinutes(2));
        Assert.Equal(35_890, m.Gained);
    }

    [Fact]
    public void A_misread_is_not_counted()
    {
        var m = new VisionExpMeter();
        m.Add(new CharacterSheet("HaViTi", 17, 318_844, 187_046), T0);
        // A digit misread: the level's whole EXP isn't the same.
        Assert.Null(m.Add(new CharacterSheet("HaViTi", 17, 965_591, 140_299), T0.AddMinutes(1)));
        // A level misread (several at once).
        Assert.Null(m.Add(new CharacterSheet("HaViTi", 71, 1_000, 2_000_000), T0.AddMinutes(2)));
        Assert.Equal(0, m.Gained);
    }
    [Fact]
    public void Started_by_the_user_the_count_kept_on_disk_is_not_gone_on_with()
    {
        VisionExpMeter.Kept? file = null;
        var t = new DateTime(2026, 12, 7, 12, 0, 0);
        var m = new VisionExpMeter(_ => file, k => file = k);
        m.Add(new CharacterSheet("HaViTi", 19, 100_000, 740_000), t);
        m.Add(new CharacterSheet("HaViTi", 19, 106_000, 734_000), t.AddMinutes(1));
        // Stopped and started again by the user: from 0.
        m.Reset(goOnFromDisk: false);
        Assert.Null(m.Add(new CharacterSheet("HaViTi", 19, 110_000, 730_000), t.AddMinutes(3)));
        Assert.Equal(0, m.Gained);
        // A restart of its own (back in the game): the kept count gone on with.
        m.Add(new CharacterSheet("HaViTi", 19, 112_000, 728_000), t.AddMinutes(4));
        m.Reset(goOnFromDisk: true);
        Assert.Equal(1_000, m.Add(new CharacterSheet("HaViTi", 19, 113_000, 727_000), t.AddMinutes(5))?.Gained);
        Assert.Equal(3_000, m.Gained);
    }

    [Fact]
    public void A_restart_for_an_update_goes_on_with_the_kept_count()
    {
        VisionExpMeter.Kept? file = null;
        var t = new DateTime(2026, 12, 7, 12, 0, 0);
        var before = new VisionExpMeter(_ => file, k => file = k);
        before.Add(new CharacterSheet("HaViTi", 19, 100_000, 740_000), t);
        before.Add(new CharacterSheet("HaViTi", 19, 106_000, 734_000), t.AddMinutes(1));
        // PARDUS restarted: a new meter, the window read again 2 minutes later.
        var after = new VisionExpMeter(_ => file, k => file = k);
        var step = after.Add(new CharacterSheet("HaViTi", 19, 110_000, 730_000), t.AddMinutes(3));
        Assert.Equal(4_000, step?.Gained);
        Assert.Equal(10_000, after.Gained);
        // An hour later: a new session.
        var later = new VisionExpMeter(_ => file, k => file = k);
        Assert.Null(later.Add(new CharacterSheet("HaViTi", 19, 150_000, 690_000), t.AddHours(1)));
        Assert.Equal(0, later.Gained);
    }
}
