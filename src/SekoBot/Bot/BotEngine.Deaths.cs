using SekoBot.Memory;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>How each death came about, kept for "Analiz → Ölümler" (<see cref="DeathRecorder"/>). Only looks on.</summary>
internal sealed partial class BotEngine
{
    private DeathRecorder? _deathsKept;
    private DeathRecorder _deaths => _deathsKept ??= new() { Suspected = () => _pvpDeathAt != null ? _suspect?.Name : null };
    private readonly PotionTally _deathPotions = new();
    private (TimeSpan At, int Count) _potionsAtDanger;
    public DeathNote? LastDeath => _deaths.Last;

    /// <summary>What the farming time goes on.</summary>
    internal TimeUse TimeUse { get; } = new();

    private void TimeUseTick(TimeSpan now)
    {
        TimeUse.Whose(CharacterName);
        if (!BotRunning || Profile.ScreenPlay)
        {
            TimeUse.Pause();
            return;
        }
        bool busy = _selling || _holdRevive || _channelSince != null || _cleaner.Active || _tidying;
        if (TimeUse.Tick(now, TimeUse.Of(ActivityText, _brain.Phase, busy)) is { } hour)
            _log(hour);
    }

    /// <summary>Where the character lay down (it may stand up elsewhere before the death is written up).</summary>
    private Memory.Vec3? _diedAt;
    private (TimeSpan At, WorldSnapshot? World) _attackedIn;

    private void DeathNoteTick(GameState state, WorldSnapshot world, TimeSpan now)
    {
        if (!BotRunning)
            return;
        if (state.Dead)
            _diedAt ??= world.Player;
        // Dead, nothing attacks any more: the last look with mobs on us counts.
        if (!state.Dead && world.Mobs.Any(m => m.AttacksMe))
            _attackedIn = (now, world);
        string doing = _tripWalking ? "satış yolunda" : _selling ? "satıcının yanında" : _cleaner.Active ? "çanta boşaltılırken" : _refill.Active ? "iksir yuvası doldurulurken" : "";
        var died = _deaths.Tick(now, state.Dead, state.Hp, Math.Max(state.Attackers.Count, state.Targets.Count(t => t.AttacksMe)), world.OtherPlayers, _deathPotions.Left(state.HpPotionsLeft, _brain.HpPotionsPressed),
            _brain.Fleeing, doing, world.MapName, world.Level, KillerNow,
            () => _attackedIn is { World: { } last } at && now - at.At < TimeSpan.FromSeconds(5) ? DangerNote.Attackers(last, 3) : "");
        if (died != null && _diedAt is { } spot)
            MapEvents.Shared.Died(died.Map, spot.X, spot.Y, DeathStory.Of(died).Title, died.At);
        if (died != null || !state.Dead && _deaths.Waiting == false)
            _diedAt = null;
        if (died != null)
            _log("💀 Ölüm: " + DeathStory.Of(died).Title + " · " + string.Join(" ", DeathStory.Of(died).Facts));
        if (died != null)
            TellDeath(died);
    }

    /// <summary>A death Telegram hears of when it is known why (the last half minute is written up ~4 s later).</summary>
    private TimeSpan? _deathToTell;
    private static readonly TimeSpan DeathStoryWithin = TimeSpan.FromSeconds(10);

    private void TellDeath(DeathNote? died)
    {
        if (_deathToTell is not { } at)
            return;
        _deathToTell = null;
        if (_clock.Elapsed - at < TimeSpan.FromMinutes(1))
            Notify(DeathStory.Notice(died, Stats.Deaths, Profile.ReviveOnDeath));
    }

    /// <summary>The player who killed us just now (told by the game, else one who had us targeted); empty: a mob, as far as known.</summary>
    private string KillerNow()
    {
        var now = DateTime.Now;
        return KillerTold(now) ?? (_pvpDeathAt != null || now - _mobHitAt > MobHitRecently
            ? _targetedBy.Where(t => now - t.Value <= TargetedBefore).OrderByDescending(t => t.Value).Select(t => t.Key).FirstOrDefault() : null) ?? "";
    }
}
