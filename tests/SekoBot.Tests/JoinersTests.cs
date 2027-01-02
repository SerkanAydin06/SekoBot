using System.Drawing;
using SekoBot.Bot;
using SekoBot.Memory;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

public class JoinersTests
{
    private static TargetInfo Mob(int id, int group, double x, bool on) =>
        new(id, Point.Empty, x, 150, 0, 100, 100, 10, false, AttacksMe: on, Group: group, Position: new Vec3(x, 0, 0));

    [Fact]
    public void Each_mob_on_us_is_told_by_where_it_came_from()
    {
        var joiners = new Joiners();
        Assert.Null(joiners.Told(TimeSpan.Zero));
        TimeSpan At(double s) => TimeSpan.FromSeconds(s);
        joiners.Tick(At(0), [Mob(1, 7, 300, true), Mob(2, 8, 400, false), Mob(3, 9, 900, false)], g => g == 7, "Mob grubu toplanıyor");
        // One beside it is woken, one far off comes while an item is picked up.
        joiners.Tick(At(4), [Mob(1, 7, 100, true), Mob(2, 8, 300, true), Mob(3, 9, 900, false)], g => g == 7, "Saldırıyor");
        joiners.Tick(At(6), [Mob(1, 7, 100, true), Mob(2, 8, 100, true), Mob(3, 9, 800, true)], g => g == 7, "Eşya alınıyor");
        Assert.Equal("🔬 Moblar nereden geldi: toplanan gruptan 1 (10 sn önce 3 m'den); başka 2 " +
            "(6 sn önce 3 m'den, dövüşülenin yanından, o sırada: Saldırıyor | 4 sn önce 8 m'den, o sırada: Eşya alınıyor).", joiners.Told(At(10)));
        // Killed or gone: no longer among them.
        joiners.Tick(At(12), [Mob(3, 9, 100, true)], _ => false, "Saldırıyor");
        Assert.StartsWith("🔬 Moblar nereden geldi: toplanan gruptan 0; başka 1 (", joiners.Told(At(12)));
        joiners.Tick(At(13), [], _ => false, "");
        Assert.Null(joiners.Told(At(13)));
    }
}
