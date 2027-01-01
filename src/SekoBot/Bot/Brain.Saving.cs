using SekoBot.Config;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// HP potions nearly gone and too little yang for more (<see cref="GameState.SavePotions"/>): the bot farms on carefully
/// until the yang is there, instead of stopping for the rest of the night. Only one group at a time, HP comes back by
/// itself between the fights, and a potion is drunk only when it is really needed.
/// </summary>
internal sealed partial class Brain
{
    /// <summary>At most this many mobs gathered, a potion only under this HP, and the next group only from this HP on.</summary>
    /// <remarks>2027-01-01: with 3 mobs and rests up to 90 % HP a quarter of the mobs an hour were left — and of the yang the
    /// potions are to be bought with. A mob brings ~15 yang and costs ~9 in HP potions, so it pays to go on killing.</remarks>
    internal const int SavingMobs = 4;
    internal const double SavingDrinkBelow = 0.55, SavingRestTo = 0.75;
    /// <summary>One rest lasts this long at most (HP that doesn't come back), then it farms this long before another.</summary>
    internal const int SavingRestMs = 25_000, SavingRestAgainMs = 20_000;
    private bool _saving;
    private TimeSpan _restSince = Never, _restEndedAt = Never;

    /// <returns>True when this tick was spent standing until HP is back.</returns>
    private bool SavingTick(GameState state, BotProfile p, List<BotAction> actions)
    {
        var now = state.Time;
        if (state.SavePotions != _saving)
        {
            _saving = state.SavePotions;
            _restSince = Never;
            actions.Add(new NoteAction(_saving
                ? $"🧪 Can iksiri az ({state.HpPotionsLeft}) ve almaya yang yetmiyor: idareli farm. Küçük gruplar kesilecek, aralarda can kendiliğinden dolacak."
                : "🧪 İdareli farm bitti; normal farma dönülüyor."));
        }
        // Not among mobs that hit us, nor with something to pick up lying here.
        if (!_saving || !p.NavigateMode || state.Hp is not double hp || hp >= SavingRestTo || state.Drops.Count > 0
            || state.Attackers.Count > 0 || state.Targets.Any(t => t.AttacksMe)
            || _restEndedAt != Never && now - _restEndedAt < Ms(SavingRestAgainMs))
        {
            _restSince = Never;
            return false;
        }
        if (_restSince == Never)
        {
            _restSince = now;
            SetMoves([], p, actions, refresh: false);
            SetAttack(false, p, actions, refresh: false);
            ReleaseTimedKeys(actions);
        }
        if (now - _restSince < Ms(SavingRestMs))
            return true;
        _restSince = Never;
        _restEndedAt = now;
        return false;
    }
}
