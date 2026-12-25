using SekoBot.Bot;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

public class DangerNoteTests
{
    [Fact]
    public void Who_hits_us_and_what_is_on_is_written()
    {
        var me = new Vec3(0, 0, 0);
        WorldMob Mob(int id, string name, int hit, bool on) => new(id, 101, name, 30, 10, 10, me, AttacksMe: on, DamageMax: hit);
        var world = new WorldSnapshot(me, null, [Mob(1, "Kurt", 40, true), Mob(2, "Kurt", 40, true), Mob(3, "Komutan", 190, true), Mob(4, "Ayı", 60, false)], 2, "c3",
            Effects: [new GameEffect(5, "Güçlü beden\nSavunma +20", TimeSpan.FromSeconds(90))]);
        string text = DangerNote.Of(world, 0.27, 12, TimeSpan.FromMinutes(3));
        Assert.Contains("Komutan (Sv 30, en çok 190 vurur), 2× Kurt", text);
        Assert.DoesNotContain("Ayı", text);
        Assert.Contains("Güçlü beden Savunma +20 90 sn", text);
        Assert.Contains("12 kırmızı iksir", text);
        Assert.Equal("Komutan ve 2 mob daha", DangerNote.Attackers(world, 1));
        Assert.Equal("Komutan, 2× Kurt", DangerNote.Attackers(world, 3));
        Assert.Contains("etkiler: yok", DangerNote.Of(world with { Effects = [] }, 0.27, -3, TimeSpan.Zero));
    }
}
