using SekoBot.Memory;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>How each death came about, kept for "Analiz → Ölümler" (<see cref="DeathRecorder"/>). Only looks on.</summary>
internal sealed partial class BotEngine
{
    private readonly DeathRecorder _deaths = new();
    public DeathNote? LastDeath => _deaths.Last;

    private void DeathNoteTick(GameState state, WorldSnapshot world, TimeSpan now)
    {
        if (!BotRunning)
            return;
        string doing = _tripWalking ? "satış yolunda" : _selling ? "satıcının yanında" : _cleaner.Active ? "çanta boşaltılırken" : _refill.Active ? "iksir yuvası doldurulurken" : "";
        var died = _deaths.Tick(now, state.Dead, state.Hp, Math.Max(state.Attackers.Count, state.Targets.Count(t => t.AttacksMe)), world.OtherPlayers, state.HpPotionsLeft,
            _brain.Fleeing, doing, world.MapName, world.Level, KillerNow);
        if (died != null)
            _log("💀 Ölüm: " + DeathStory.Of(died).Title + " · " + string.Join(" ", DeathStory.Of(died).Facts));
    }

    /// <summary>The player who killed us just now (told by the game, else one who had us targeted); empty: a mob, as far as known.</summary>
    private string KillerNow()
    {
        var now = DateTime.Now;
        return KillerTold(now) ?? (_pvpDeathAt != null || now - _mobHitAt > MobHitRecently
            ? _targetedBy.Where(t => now - t.Value <= TargetedBefore).OrderByDescending(t => t.Value).Select(t => t.Key).FirstOrDefault() : null) ?? "";
    }
}
