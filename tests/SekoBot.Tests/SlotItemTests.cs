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
