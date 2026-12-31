using SekoBot.Config;
using SekoBot.Input;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// "En iyi alanı bul": <see cref="FarmSpotFinder"/> picks the best place from the game's list of the whole map, at once.
/// Without the list the character looks around (where it stands, then a short walk ~30 m to each side, about a minute). It is saved in the profile; with "Kayıtlı alanda başla" the bot walks
/// there before it starts farming.
/// </summary>
internal sealed partial class BotEngine
{
    private Task? _scanTask;
    private CancellationTokenSource? _scanCts;

    public bool ScanningArea => _scanTask is { IsCompleted: false };

    /// <summary>Raised from a worker thread when the area scan ended (message for the log); save the profile.</summary>
    public event Action<string>? AreaScanFinished;

    public bool StartAreaScan(out string error)
    {
        error = "";
        if (BotRunning)
            error = "Önce botu durdur.";
        else if (ScanningArea)
            error = "Alan zaten taranıyor.";
        else if (ScanningMarket)
            error = "Pazar taranıyor; önce onu durdur.";
        else if (GameMinimized)
            error = "Oyun simge durumunda; önce oyunu aç.";
        else if (World == null)
            error = "Oyunun belleği okunamıyor (" + _memoryStatus + ").";
        if (error.Length > 0)
            return false;
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        _scanCts = cts;
        _scanTask = Task.Run(async () =>
        {
            string message;
            try { message = await ScanAreaAsync(cts.Token); }
            catch (OperationCanceledException) { message = "Alan taraması durduruldu."; }
            catch (Exception ex) { message = "Alan taraması hatası: " + ex.Message; }
            _log(message);
            AreaScanFinished?.Invoke(message);
        });
        return true;
    }

    public void StopAreaScan() => _scanCts?.Cancel();

    /// <summary>How far the best place is looked for on the whole map (world units, 300 m).</summary>
    private const double WholeMapReach = 30_000;

    /// <summary>The best place on the whole map the character can walk to and whose mobs it can take; null when none is known.</summary>
    private FarmSpot? BestOnMap(WorldSnapshot world, CancellationToken token)
    {
        var profile = Profile;
        var now = DateTime.Now;
        var mobs = WholeMap(world).Where(m => !MobFit.TooHard(m, profile, world.Level) && !_noGo.Blocked(world.MapName, m.Position, now)).ToList();
        var terrain = _terrain.Of(world.MapName);
        var shut = new List<Vec3>();
        for (int i = 0; i < 6; i++)
        {
            token.ThrowIfCancellationRequested();
            var spot = FarmSpotFinder.Best(mobs, profile, world.Player, world.MapName, world.AttackPower, WholeMapReach, RespawnSeconds,
                at => shut.All(s => s.DistanceXY(at) > 2000), world.Level);
            if (spot == null || terrain == null || terrain.WayTo(world.Player, spot.Position, room: WholeMapReach, roads: true) is { Count: > 0 })
                return spot;
            shut.Add(spot.Position); // behind a wall or a cliff: the next best
        }
        return null;
    }

    private string SpotFound(FarmSpot spot, Vec3 from, string where)
    {
        Profile.FarmSpot = spot;
        string found = $"En iyi farm alanı bulundu ✓ ({where}, {spot.Position.DistanceXY(from) / 100:0} m uzakta): 15 m içinde {spot.Mobs} mob — {spot.Names}. ";
        return found + (Profile.MySpot is { } mine && mine.MapName == spot.MapName
            ? "Kendi kaydettiğin alan öncelikli: bot buraya gitsin istersen onu sil."
            : "\"Kayıtlı alanda başla\" işaretliyse bot başlayınca oraya gider.");
    }

    private async Task<string> ScanAreaAsync(CancellationToken token)
    {
        if (World is { } here && BestOnMap(here, token) is { } best)
            return SpotFound(best, here.Player, "bütün haritaya bakıldı");
        var seen = new Dictionary<int, WorldMob>();
        void Look()
        {
            if (World is { } w)
                foreach (var mob in w.Mobs)
                    seen[mob.Id] = mob;
        }
        var startWorld = World!;
        var start = startWorld.Player;
        Look();
        _log("En iyi farm alanı aranıyor: karakter dört yöne kısa yürüyecek (yaklaşık 1 dk). Oyuna dokunma.");
        using var input = new InputExecutor(_window, false, _log, () => null, () => null, _ => { }, _ => { }, background: true);
        (double X, double Y)[] legs = [(3000, 0), (0, 3000), (-3000, 0), (0, -3000)];
        foreach (var (dx, dy) in legs)
        {
            if (World?.Stats is { } stats && stats.HpFraction < 0.5)
            {
                _log("Can azaldı; tarama kısa kesildi.");
                break;
            }
            await WalkToAsync(input, start with { X = start.X + dx, Y = start.Y + dy }, TimeSpan.FromSeconds(15), token, Look);
        }
        Look();
        var spot = FarmSpotFinder.Best(seen.Values, Profile, start, startWorld.MapName, World?.AttackPower ?? 0, respawn: RespawnSeconds, level: startWorld.Level);
        if (spot == null)
            return "En iyi alan bulunamadı: çevrede uygun mob görülmedi (Hedef sekmesindeki filtrelere de bak).";
        return SpotFound(spot, World?.Player ?? start, "yakın çevreye bakıldı");
    }

    /// <summary>Walks to a world point with W/A/S/D (directions from the camera), looking around on the way.</summary>
    private async Task WalkToAsync(InputExecutor input, Vec3 target, TimeSpan limit, CancellationToken token, Action look, double near = 300)
    {
        var held = new HashSet<Keys>();
        var keys = Profile.Keys;
        var started = _clock.Elapsed;
        var lastMove = _clock.Elapsed;
        Vec3? last = null;
        List<Vec3>? way = null;
        var wayAt = TimeSpan.Zero;
        try
        {
            while (_clock.Elapsed - started < limit)
            {
                token.ThrowIfCancellationRequested();
                look();
                if (World is not { Camera: { } camera } world)
                {
                    await Task.Delay(250, token);
                    continue;
                }
                if (world.Player.DistanceXY(target) < near)
                    break;
                if (last is Vec3 l && world.Player.DistanceXY(l) > 30)
                    lastMove = _clock.Elapsed;
                else if (_clock.Elapsed - lastMove > TimeSpan.FromSeconds(2))
                    break; // stuck: on to the next leg
                last = world.Player;
                // Around the walls, houses and rocks of the map: towards the next corner of the way.
                var aim = Aim(world, target, ref way, ref wayAt);
                var (right, up) = camera.ToScreenDirection(aim.X - world.Player.X, aim.Y - world.Player.Y);
                double length = Math.Max(1e-6, Math.Sqrt(right * right + up * up));
                double sx = right / length, sy = -up / length;
                var want = new HashSet<Keys>();
                if (sx > 0.38) want.Add(keys.MoveRight);
                if (sx < -0.38) want.Add(keys.MoveLeft);
                if (sy > 0.38) want.Add(keys.MoveBack);
                if (sy < -0.38) want.Add(keys.MoveForward);
                foreach (var k in held.Where(k => !want.Contains(k)).ToList())
                {
                    input.Enqueue(new KeyUpAction(k));
                    held.Remove(k);
                }
                foreach (var k in want.Where(held.Add))
                    input.Enqueue(new KeyDownAction(k));
                await Task.Delay(250, token);
            }
        }
        finally
        {
            foreach (var k in held)
                input.Enqueue(new KeyUpAction(k));
            await Task.Delay(300, CancellationToken.None);
        }
    }

    /// <summary>"Bu alanı kaydet": where the character stands now becomes the user's own farm spot,
    /// started at from now on (also after the bot is stopped and started again).</summary>
    public string SaveMySpot()
    {
        if (World is not { MapName.Length: > 0 } world)
            return "Karakterin yeri okunamadı; önce oyunu bağla.";
        var profile = Profile;
        var spot = new FarmSpot
        {
            MapName = world.MapName, X = world.Player.X, Y = world.Player.Y, Z = world.Player.Z,
            FoundAt = DateTime.Now, Names = "senin kaydettiğin alan",
        };
        lock (_botGate)
        {
            profile.MySpot = spot;
            profile.UseFarmSpot = true;
            if (BotRunning)
            {
                _farmSpot = spot.Position;
                _botHome = spot.Position;
                _brain.NewFarmSpot(); // the area is around here from now on
            }
        }
        return $"📌 Bu alan kaydedildi ({world.MapName}). Bot artık her başlatışta buraya gelip buradan başlar; " +
               $"alan sınırı ({profile.LeashMeters:0} m) bu noktanın çevresidir.";
    }

    /// <summary>A farm area is saved on this map and we are not in it: the bot is (or will be) walking there — through
    /// the town too, which doesn't stop it (seen: started in town, "güvenli bölge" stopped it before it got out).</summary>
    private bool GoingToFarm(WorldSnapshot world, BotProfile profile) =>
        UsableFarmSpot(world, profile, out _) is Vec3 spot && spot.DistanceXY(world.Player) > Math.Max(profile.LeashMeters * 100, 2000);

    /// <summary>The saved farm spot, when it is to be used now (same map, not too far).</summary>
    private Vec3? UsableFarmSpot(WorldSnapshot? world, BotProfile profile, out string? why)
    {
        why = null;
        if (!profile.UseFarmSpot || world == null)
            return null;
        // The place the user saved comes first (on its map).
        // Anywhere on the same map: the way there is found across the whole map (around mountains, slopes, rocks).
        if (profile.MySpot is { } mine && mine.MapName == world.MapName)
            return mine.Position;
        if (profile.FarmSpot is not { } spot)
        {
            why = "Kayıtlı farm alanı yok; önce \"En iyi alanı bul\"a bas. Bot durduğu yerde başlıyor.";
            return null;
        }
        if (spot.MapName != world.MapName)
        {
            why = $"Kayıtlı farm alanı başka haritada ({spot.MapName}); bot durduğu yerde başlıyor.";
            return null;
        }
        return spot.Position;
    }
}
