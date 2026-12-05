using SekoBot.Capture;
using SekoBot.Memory;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>Reading the game from the picture alone (being built): checked against memory first.</summary>
internal sealed partial class BotEngine
{
    /// <summary>How often the screen's readings are written beside memory's.</summary>
    private static readonly TimeSpan CompareEvery = TimeSpan.FromSeconds(15);
    /// <summary>Within this (5 %) a bar read off the screen counts as right.</summary>
    internal const double ScreenRight = 0.05;

    private TimeSpan _comparedAt = TimeSpan.FromDays(-1);
    private int _compared, _comparedRight, _framesKept;
    /// <summary>Mobs so far: found by name on screen, of them standing where memory has a mob, and memory's on screen.</summary>
    private int _mobsSeen, _mobsRight, _mobsInMemory, _mobsMatched;
    /// <summary>Items on the ground so far, the same way.</summary>
    private int _itemsSeen, _itemsRight, _itemsInMemory;
    /// <summary>Times the items still someone's (an owner's name over them) were counted, and counted the same as memory.</summary>
    private int _ownedCompared, _ownedRight;
    /// <summary>Screens kept when the reading was off, at most (to see what was read wrong).</summary>
    private const int KeepFramesMost = 20;

    /// <summary>Where the screens read wrong are kept.</summary>
    internal static string WrongFolder => Path.Combine(Config.ProfileStore.Directory, "ekran-uyumsuz");

    /// <summary>
    /// Every 15 s: the HP / MP / target bars and the mobs read off the screen, written beside memory's (the user's test
    /// before the bot plays from the picture alone), with how many readings so far were right.
    /// </summary>
    private void CompareScreen(Frame frame, WorldSnapshot? world, TimeSpan now)
    {
        if (world != null)
        {
            KeepDeathScreens(frame, world);
            CompareMotion(frame, world, now);
            KeepMinimapSample(frame, world, now);
        }
        if (now - _comparedAt < CompareEvery || world?.Stats is not { MaxHp: > 0 } stats)
            return;
        _comparedAt = now;
        var bars = ScreenBars.Read(frame);
        double hp = stats.HpFraction, mp = stats.MaxMp > 0 ? (double)stats.Mp / stats.MaxMp : 0, target = world.TargetHp;
        bool right = Near(bars.Hp, hp) && Near(bars.Mp, mp) && Near(bars.Target, target);
        _compared++;
        if (right)
            _comparedRight++;
        string? kept = right ? null : KeepFrame(frame, $"can{hp * 100:0}_mana{mp * 100:0}_hedef{target * 100:0}");
        _log($"👁 Ekrandan: can {Pct(bars.Hp)} (bellek {Pct(hp)}) · mana {Pct(bars.Mp)} (bellek {Pct(mp)}) · hedef {Pct(bars.Target)} (bellek {Pct(target)}) " +
             $"{(right ? "✓" : "⚠")} — şimdiye kadar {_comparedRight}/{_compared} doğru." + (kept != null ? $" (ekran kaydedildi: {kept})" : ""));
        CompareMobs(frame, world, bars.TargetArea);
        CompareItems(frame, world, bars.TargetArea);
        LogMotion();
    }

    /// <summary>The ground's look a moment ago, where memory had the character then, and when.</summary>
    private GroundThumb? _thumb;
    private Vec3 _thumbAt;
    private TimeSpan _thumbTime;
    /// <summary>Seconds looked at since the last line / so far: walking by the screen, by memory, both the same.</summary>
    private int _motionScreen, _motionMemory, _motionSame, _motionAll, _motionSameAll, _motionAllAll;
    /// <summary>Within this the character counts as standing in memory (map units a second; 100 = 1 m).</summary>
    private const double StandingMost = 40;
    private static readonly TimeSpan MotionEvery = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Every second: did the ground slide on screen (the character walked), beside whether memory's position
    /// changed. Standing still on screen while the bot walks is how the picture will tell it is stuck.
    /// </summary>
    private void CompareMotion(Frame frame, WorldSnapshot world, TimeSpan now)
    {
        if (now - _thumbTime < MotionEvery)
            return;
        var thumb = ScreenMotion.Thumb(frame);
        var before = _thumb;
        var at = _thumbAt;
        var gap = now - _thumbTime;
        (_thumb, _thumbAt, _thumbTime) = (thumb, world.Player, now);
        // Only right after the last look (not after a pause), alive, nothing in the way.
        if (before == null || thumb == null || world.Dead || gap > MotionEvery * 2 || State is { PopupTarget: not null })
            return;
        if (ScreenMotion.Slide(before, thumb) is not double slide)
            return;
        bool screenWalks = slide > 0, memoryWalks = world.Player.DistanceXY(at) / gap.TotalSeconds > StandingMost;
        _motionAll++;
        _motionAllAll++;
        if (screenWalks)
            _motionScreen++;
        if (memoryWalks)
            _motionMemory++;
        if (screenWalks == memoryWalks)
        {
            _motionSame++;
            _motionSameAll++;
        }
        else if (_motionFramesKept < MotionFramesMost && KeepFrame(frame, $"hareket-ekran{slide:0}px_bellek{world.Player.DistanceXY(at):0}") is { } kept)
        {
            _motionFramesKept++;
            _log($"👁 Hareket uyuşmadı: ekrana göre {(screenWalks ? $"yürüyor ({slide:0} px kaydı)" : "duruyor")}, belleğe göre " +
                 $"{(memoryWalks ? "yürüyor" : "duruyor")} ({world.Player.DistanceXY(at) / 100:0.0} m). (ekran kaydedildi: {kept})");
        }
    }

    private int _motionFramesKept;
    private const int MotionFramesMost = 6;

    private void LogMotion()
    {
        if (_motionAll == 0)
            return;
        _log($"👁 Hareket: son {_motionAll} sn'de ekrana göre {_motionScreen} sn yürüdü, belleğe göre {_motionMemory} sn; " +
             $"{_motionSame}/{_motionAll} saniye aynı {(_motionSame == _motionAll ? "✓" : "⚠")} — şimdiye kadar %{Share(_motionSameAll, _motionAllAll)} aynı.");
        _motionAll = _motionScreen = _motionMemory = _motionSame = 0;
    }

    /// <summary>Memory said dead / the button ready last time (to keep each screen once).</summary>
    private bool _screenDead, _screenReviveReady;
    private int _deathFramesKept;

    /// <summary>
    /// The death window as the game shows it, kept to learn it from (it can't be brought on at will): once when
    /// the character dies ("Burada yeniden başla" still grey), once when the button can be clicked.
    /// </summary>
    private void KeepDeathScreens(Frame frame, WorldSnapshot world)
    {
        if (world.Dead && !_screenDead || world.ReviveReady && !_screenReviveReady)
        {
            string what = world.ReviveReady ? "olum-dugme-hazir" : "olum-pencere";
            if (_deathFramesKept < 6)
            {
                _framesKept--; // not counted with the wrong readings
                if (KeepFrame(frame, what) is { } kept)
                {
                    _deathFramesKept++;
                    _log($"👁 Ölüm ekranı kaydedildi (görüntüden tanımayı öğrenmek için): {kept}");
                }
                else
                    _framesKept++;
            }
        }
        (_screenDead, _screenReviveReady) = (world.Dead, world.ReviveReady);
    }

    /// <summary>The items on the ground found on screen by their names, beside where memory has items on screen.</summary>
    private void CompareItems(Frame frame, WorldSnapshot world, Rectangle? targetBar)
    {
        if (world.Camera is not CameraView camera)
            return;
        int w = frame.Width, h = frame.Height;
        var found = ScreenItems.Find(frame, targetBar);
        var screen = found.Select(i => (PointF)i.Spot).ToList();
        var onScreen = (world.Drops ?? [])
            .Select(d => camera.ToScreen(d.Position, w, h) is PointF p && OnPlayfield(p, w, h) ? (d, p) : ((GroundItem, PointF)?)null)
            .OfType<(GroundItem Item, PointF At)>().ToList();
        var memory = onScreen.Select(d => d.At).ToList();
        // Still someone's: on screen the owner's name over it; in memory its owner's name not taken off yet. (The
        // game writes no owner over yang.)
        int ownedScreen = found.Count(i => i.Owned);
        int ownedMemory = onScreen.Count(d => d.Item.Locked && d.Item.Vnum != 1);
        int othersMemory = onScreen.Count(d => !d.Item.Mine && d.Item.Takeable == false);
        if (screen.Count == 0 && memory.Count == 0)
            return;
        int rightOnes = Matched(screen, memory, h * 0.06);
        _itemsSeen += screen.Count;
        _itemsRight += rightOnes;
        _itemsInMemory += memory.Count;
        _ownedCompared++;
        if (ownedScreen == ownedMemory)
            _ownedRight++;
        int wrong = screen.Count - rightOnes;
        string? kept = wrong > 0 || rightOnes < memory.Count || ownedScreen != ownedMemory
            ? KeepFrame(frame, $"esya-ekran{screen.Count}_bellek{memory.Count}_yanlis{wrong}_sahipli{ownedScreen}-{ownedMemory}") : null;
        _log($"👁 Eşyalar: ekranda ismiyle {screen.Count} eşya bulundu, bellekte ekranda {memory.Count} eşya var; {rightOnes} tanesi aynı yerde" +
             (wrong > 0 ? $", {wrong} tanesi yanlış ⚠" : rightOnes < memory.Count ? " (bazıları bulunamadı) ⚠" : " ✓") +
             $" · sahipli: ekranda {ownedScreen}, bellekte {ownedMemory}" + (othersMemory > 0 ? $" ({othersMemory} tanesi başkasının)" : "") +
             (ownedScreen == ownedMemory ? " ✓" : " ⚠") + $" (sahiplik şimdiye kadar {_ownedRight}/{_ownedCompared} doğru)" +
             $" — şimdiye kadar bulunanların %{Share(_itemsRight, _itemsSeen)}'i doğru, bellektekilerin %{Share(_itemsRight, _itemsInMemory)}'i bulundu." +
             (kept != null ? $" (ekran kaydedildi: {kept})" : ""));
    }

    /// <summary>How many of the points found on screen stand by one of memory's (each of memory's taken once).</summary>
    private static int Matched(List<PointF> screen, List<PointF> memory, double near)
    {
        var free = new List<PointF>(memory);
        int count = 0;
        foreach (var s in screen)
        {
            int best = -1;
            double bestD = near;
            for (int i = 0; i < free.Count; i++)
            {
                double d = Math.Sqrt(Math.Pow(free[i].X - s.X, 2) + Math.Pow(free[i].Y - s.Y, 2));
                if (d <= bestD)
                    (best, bestD) = (i, d);
            }
            if (best >= 0)
            {
                count++;
                free.RemoveAt(best);
            }
        }
        return count;
    }

    /// <summary>
    /// The mobs found on screen by their names, beside where memory has mobs on screen: a mob found where memory has
    /// none is a wrong find (the bot would click at nothing); a mob of memory's with no name on screen is one the
    /// picture misses (the game doesn't write every mob's name).
    /// </summary>
    private void CompareMobs(Frame frame, WorldSnapshot world, Rectangle? targetBar)
    {
        if (world.Camera is not CameraView camera)
            return;
        int w = frame.Width, h = frame.Height;
        var screen = ScreenMobs.Find(frame, targetBar);
        var memory = world.Mobs.Where(m => m.Hp > 0)
            .Select(m => camera.ToScreen(m.Position, w, h) is PointF p && OnPlayfield(p, w, h) ? p : (PointF?)null)
            .OfType<PointF>().ToList();
        // Each found mob to the closest of memory's, near enough (7 % of the height, 70 px at 1000).
        int rightOnes = Matched([.. screen.Select(m => (PointF)m.Body)], memory, h * 0.07);
        _mobsSeen += screen.Count;
        _mobsRight += rightOnes;
        _mobsInMemory += memory.Count;
        _mobsMatched += rightOnes;
        int wrong = screen.Count - rightOnes;
        string? kept = wrong > 0 ? KeepFrame(frame, $"mob-ekran{screen.Count}_bellek{memory.Count}_yanlis{wrong}") : null;
        _log($"👁 Moblar: ekranda ismiyle {screen.Count} mob bulundu, bellekte ekranda {memory.Count} mob var; {rightOnes} tanesi aynı yerde" +
             (wrong > 0 ? $", {wrong} tanesi yanlış ⚠" : " ✓") +
             $" — şimdiye kadar bulunanların %{Share(_mobsRight, _mobsSeen)}'i doğru, bellektekilerin %{Share(_mobsMatched, _mobsInMemory)}'i bulundu." +
             (kept != null ? $" (ekran kaydedildi: {kept})" : ""));
    }

    /// <summary>The screen kept in <see cref="WrongFolder"/>, named by what memory said; null: not kept.</summary>
    private string? KeepFrame(Frame frame, string what)
    {
        if (_framesKept >= KeepFramesMost)
            return null;
        try
        {
            Directory.CreateDirectory(WrongFolder);
            string name = $"{DateTime.Now:yyyyMMdd-HHmmss}_{what}.png";
            Recording.RecordingFormat.SavePng(frame, Path.Combine(WrongFolder, name));
            _framesKept++;
            return name;
        }
        catch (Exception ex)
        {
            _log("Ekran kaydedilemedi: " + ex.Message);
            return null;
        }
    }

    private static int Share(int part, int all) => all == 0 ? 0 : (int)Math.Round(100.0 * part / all);

    private static bool Near(double? screen, double memory) => screen is double s && Math.Abs(s - memory) <= ScreenRight;

    private static string Pct(double? v) => v is double d ? $"%{d * 100:0}" : "bulunamadı";
}
