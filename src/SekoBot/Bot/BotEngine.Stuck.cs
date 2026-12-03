using SekoBot.Config;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// The stuck watch: farming with no EXP for long means something holds the bot (a wall, a window, no mobs it can
/// reach). Told after <see cref="StuckTellAfter"/>, stopped after <see cref="StuckStopAfter"/> (nothing gained by
/// going on; the user is told on Telegram either way).
/// </summary>
internal sealed partial class BotEngine
{
    internal static readonly TimeSpan StuckTellAfter = TimeSpan.FromMinutes(10), StuckStopAfter = TimeSpan.FromMinutes(20);
    private TimeSpan _stuckSince = TimeSpan.MinValue;
    private long _stuckExp = -1;
    private int _stuckKills = -1;
    private bool _stuckTold;
    /// <summary>Set when the bot is to stop for it (done by the work loop).</summary>
    private string? _stuckStop;

    private void ResetStuck()
    {
        _stuckSince = TimeSpan.MinValue;
        _stuckExp = -1;
        _stuckKills = -1;
        _stuckTold = false;
        _stuckStop = null;
    }

    private void StuckTick(WorldSnapshot world, BotProfile profile, TimeSpan now)
    {
        // Not farming for EXP (attack off, following), or busy with what gives none: selling, a channel change,
        // dead (the death watch decides): the clock starts again.
        bool waiting = !profile.Attack || _selling || _channelSince != null || world.Dead || world.InSafeZone || _stuckSince == TimeSpan.MinValue;
        // Mobs dying count as well (seen 2026-11-25 06:41: fighting on, the EXP read stood still for 10 minutes
        // around a level up — "takılmış olabilir" while it wasn't).
        if (waiting || _session.Exp != _stuckExp || _session.Kills != _stuckKills)
        {
            if (_stuckTold && !waiting)
                Report("✅ EXP yeniden geliyor; bot toparlandı.");
            _stuckSince = now;
            _stuckExp = _session.Exp;
            _stuckKills = _session.Kills;
            _stuckTold = false;
            return;
        }
        var still = now - _stuckSince;
        if (!_stuckTold && still >= StuckTellAfter)
        {
            _stuckTold = true;
            Report($"⚠ {(int)still.TotalMinutes} dakikadır hiç EXP gelmiyor; bot bir yere takılmış olabilir. " +
                   $"{(int)(StuckStopAfter - still).TotalMinutes} dakika daha böyle giderse durdurulacak.");
        }
        else if (still >= StuckStopAfter && _stuckStop == null)
            _stuckStop = $"{(int)still.TotalMinutes} dakikadır hiç EXP gelmedi (takılmış ya da yakında vurulacak mob yok)";
    }

    /// <summary>The stop reason when the character stays in one place however it tries (told on Telegram only with
    /// <see cref="BotProfile.NotifyStuck"/>).</summary>
    internal const string PinnedReason = "karakter sıkıştı";
    /// <summary>How long the character may stay pinned (walking, not getting anywhere) before the bot stops.</summary>
    internal static readonly TimeSpan PinnedStopAfter = TimeSpan.FromMinutes(2);
    /// <summary>Moved less than this from where it got stuck: still the same place (3 m).</summary>
    internal const double PinnedSamePlace = 300;
    /// <summary>
    /// The camera is moved only as the last resort: when the character's place hasn't changed at all (not
    /// <see cref="FrozenMoves"/>) for this long, whatever was tried, and no mob stands by it (the user: "moblar yan yana
    /// duruyor, geçiş zor oluyor; bi süre denesin, kameraya sadece koordinat ne yaparsa yapsın değişmiyorsa").
    /// </summary>
    internal static readonly TimeSpan CameraAfter = TimeSpan.FromSeconds(20);
    /// <summary>Moved at least this (1 m): the character's place changed (not frozen).</summary>
    internal const double FrozenMoves = 100;
    /// <summary>The camera tried this many times at most in one place.</summary>
    internal const int CameraTriesMost = 6;
    private Vec3? _pinnedAt;
    private TimeSpan _pinnedSince, _pinnedLast;

    /// <summary>
    /// A walk was held up at <paramref name="me"/>: how long the character has been pinned around there (held up again
    /// and again without getting 3 m away; a hold-up more than 15 s after the last one starts a new count).
    /// </summary>
    private TimeSpan NotePinned(Vec3 me, TimeSpan now)
    {
        if (_pinnedAt is not Vec3 at || at.DistanceXY(me) > PinnedSamePlace || now - _pinnedLast > TimeSpan.FromSeconds(15))
        {
            _pinnedAt = me;
            _pinnedSince = now;
        }
        _pinnedLast = now;
        return now - _pinnedSince;
    }

    /// <summary>The stop for a pinned character, with where it is.</summary>
    internal static string PinnedStop(string map, Vec3 at, TimeSpan forTime) =>
        $"{PinnedReason}: {(int)forTime.TotalMinutes} dakikadır aynı yerden çıkamıyor ({map}, {at.X / 100:0}, {at.Y / 100:0}); kamera ve yön değiştirmek işe yaramadı, elle kurtarılmalı";

    private void Report(string text)
    {
        _log(text);
        Notify(text);
    }
}
