using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Memory;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

public class SlotItemTests
{
    private static GameState State(double s, int? item, params GameEffect[] effects) =>
        new(TimeSpan.FromSeconds(s), 1920, 1080, 1, 1, 0, 1) { Effects = effects, Slot5Item = item };

    private static int Presses(Brain brain, GameState state) =>
        brain.Tick(state).OfType<KeyTapAction>().Count(k => k.Key == Keys.D5);

    private static readonly GameEffect Exp = new(66, "EXP +%10", TimeSpan.FromMinutes(30));
    private static readonly GameEffect Speed = new(8, "Hareket hızı arttırıldı", TimeSpan.FromMinutes(30));
    private static readonly GameEffect Buff = new(19, "Güçlü beden", null);

    [Fact]
    public void PunchIsUsedWhenItsEffectsAreOff()
    {
        var p = new BotProfile { LeashMeters = 0 };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        Assert.Equal(0, Presses(brain, State(1, null, Buff)));         // nothing on slot 5
        Assert.Equal(0, Presses(brain, State(2, 50216, Buff, Exp)));   // on already
        Assert.Equal(1, Presses(brain, State(3, 50216, Buff)));        // off: used
        Assert.Equal(0, Presses(brain, State(4, 50216, Buff)));        // waits for it
        // Came up: EXP and speed learnt; on for 30 minutes.
        Assert.Equal(0, Presses(brain, State(8, 50216, Buff, Exp, Speed)));
        Assert.Equal(0, Presses(brain, State(600, 50216, Buff, Speed)));
        // Still a second on it: waits; ended (still listed): used again.
        Assert.Equal(0, Presses(brain, State(1800, 50216, Buff, Exp with { Left = TimeSpan.FromSeconds(1) })));
        Assert.Equal(1, Presses(brain, State(1801, 50216, Buff, Exp with { Left = TimeSpan.FromSeconds(-1) })));
        // The ended one is still listed: not "used", pressed again.
        var used = brain.Tick(State(1805, 50216, Buff, Exp with { Left = TimeSpan.FromSeconds(-5) }));
        Assert.DoesNotContain(used.OfType<NoteAction>(), n => n.Text.Contains("kullanıldı"));
        Assert.Contains(used.OfType<KeyTapAction>(), k => k.Key == Keys.D5);
        // The new one comes up under the same number: seen as used.
        used = brain.Tick(State(1809, 50216, Buff, Exp));
        Assert.Contains(used.OfType<NoteAction>(), n => n.Text.Contains("kullanıldı") && n.Text.Contains("30 dk"));
        Assert.Equal(0, Presses(brain, State(1820, 50216, Buff, Exp)));
    }

    [Fact]
    public void AnEffectThatLooksEndedTooEarlyIsTriedOn()
    {
        // 2026-12-20: the VM's clock ran 90 s ahead; the game took the Punç only when its own 30 minutes were over.
        var p = new BotProfile { LeashMeters = 0 };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        Assert.Equal(1, Presses(brain, State(1, 50216)));
        Assert.Equal(0, Presses(brain, State(5, 50216, Exp)));
        double took = 0;
        int presses = 0;
        for (double s = 1700; s < 2000 && took == 0; s += 0.5)
        {
            int n = Presses(brain, State(s, 50216));
            presses += n;
            if (n > 0 && s >= 1790)
                took = s;
        }
        Assert.InRange(took, 1790, 1815);
        Assert.InRange(presses, 4, 9);
        var used = brain.Tick(State(took + 4, 50216, Exp));
        Assert.Contains(used.OfType<NoteAction>(), n => n.Text.Contains("kullanıldı"));
        // Run out (none left to use): not pressed for ever.
        presses = 0;
        for (double s = 4000; s < 4800; s += 0.5)
            presses += Presses(brain, State(s, 50216));
        Assert.Equal(17, presses);
    }

    [Fact]
    public void AnEffectOnBeforeTheStartIsTriedOnToo()
    {
        // 2026-12-20 17:36: PARDUS was updated while the Punç was on; it ended for the bot 90 s early.
        var p = new BotProfile { LeashMeters = 0 };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        Assert.Equal(0, Presses(brain, State(1, 50216, Exp)));
        bool took = false;
        for (double s = 600; s < 720; s += 0.5)
            took |= Presses(brain, State(s, 50216)) > 0 && s >= 690;
        Assert.True(took);
    }

    [Fact]
    public void AnEffectThatEndedWhilePardusWasUpdatedIsTriedOnToo()
    {
        // 2027-01-02 17:36: the first look after the update shows it ended, yet listed; the game takes the next one a minute later.
        var p = new BotProfile { LeashMeters = 0 };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        bool took = false;
        for (double s = 1; s < 120; s += 0.5)
            took |= Presses(brain, State(s, 50216, Exp with { Left = TimeSpan.FromSeconds(-s) })) > 0 && s >= 60;
        Assert.True(took);
    }

    [Fact]
    public void ThreePressesWithoutAnEffectRest()
    {
        var p = new BotProfile { LeashMeters = 0 };
        var brain = new Brain(() => p);
        brain.Start(TimeSpan.Zero);
        int presses = 0;
        for (double s = 1; s < 120; s += 0.5)
            presses += Presses(brain, State(s, 50216));
        Assert.Equal(3, presses);
        for (double s = 120; s < 600; s += 0.5)
            presses += Presses(brain, State(s, 50216));
        Assert.Equal(3, presses); // resting 10 minutes
        for (double s = 600; s < 640; s += 0.5)
            presses += Presses(brain, State(s, 50216));
        Assert.True(presses > 3);
    }
}
