using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode, as the memory mode does: no EXP and no kill for long (something holds the bot: told after
/// <see cref="StuckTellAfter"/>, stopped after <see cref="StuckStopAfter"/>), and the HP potions run out with no way to
/// buy more (the setting "Pot azalınca kaç": stopped once the fight is over, so the character isn't killed).
/// </summary>
internal sealed partial class BotEngine
{
    private TimeSpan? _visionStillSince;
    private long _visionStillExp = -1;
    private int _visionStillKills = -1;
    private bool _visionStillTold, _potionsWereAbove, _potionsOutTold;
    /// <summary>Set to stop the bot (done at the end of the tick).</summary>
    private string? _visionStop;

    private void VisionStuckTick(TimeSpan now)
    {
        var brain = Vision;
        // Busy with what gives no EXP (a trip, the bag, dead, a break): the clock starts again.
        bool waiting = !Profile.Attack || _sellTrip != SellTrip.None || _bag?.Active == true || now < _restUntil || brain.Dead
                       || brain.OnBreak || brain.Starting != VisionBrain.StartStep.Done || _visionStillSince == null;
        if (waiting || _exp.Gained != _visionStillExp || brain.Kills != _visionStillKills)
        {
            if (_visionStillTold && !waiting)
                Report("✅ EXP yeniden geliyor; bot toparlandı.");
            _visionStillSince = now;
            _visionStillExp = _exp.Gained;
            _visionStillKills = brain.Kills;
            _visionStillTold = false;
            return;
        }
        var still = now - (_visionStillSince ?? now);
        if (!_visionStillTold && still >= StuckTellAfter)
        {
            _visionStillTold = true;
            Report($"⚠ {(int)still.TotalMinutes} dakikadır hiç EXP gelmiyor ve mob kesilmiyor; bot bir yere takılmış olabilir. " +
                   $"{(int)(StuckStopAfter - still).TotalMinutes} dakika daha böyle giderse durdurulacak.");
        }
        else if (still >= StuckStopAfter && _visionStop == null)
            _visionStop = $"{(int)still.TotalMinutes} dakikadır hiç EXP gelmedi (takılmış ya da yakında vurulacak mob yok)";
    }

    private void VisionPotionsOutTick(TimeSpan now)
    {
        int limit = Profile.RetreatAtPotions;
        if (limit <= 0 || _sellTrip != SellTrip.None || StoppingAfterFight || Potions.Left(PotionKind.Hp) is not int left)
            return;
        // Only potions going down to the limit while the bot runs count (too few already at the start: told once).
        if (left > limit)
        {
            _potionsWereAbove = true;
            _potionsOutTold = false;
            return;
        }
        // The trip to the seller will buy them: nothing to do yet.
        bool canBuy = Profile.BuyPotions && SellRoadsKnown() && now - _couldntBuyAt[(int)PotionKind.Hp] >= CouldntBuyFor;
        if (canBuy)
            return;
        if (!_potionsWereAbove)
        {
            if (!_potionsOutTold)
            {
                _potionsOutTold = true;
                _log($"🧪 Çok az can iksiri var ({left}) ve satıcıdan alınamıyor; dikkat (bot başlarken zaten azdı, durdurulmuyor).");
            }
            return;
        }
        _potionsWereAbove = false;
        string why = $"can iksiri bitiyor ({left} kaldı) ve satıcıdan alınamıyor";
        _log($"🧪 {char.ToUpper(why[0])}{why[1..]}; karakter ölmesin diye dövüş bitince bot durduruluyor.");
        Notify($"🧪 {char.ToUpper(why[0])}{why[1..]}; bot dövüş bitince duruyor.");
        if (Vision.InFight)
        {
            _stopAfterFight = why;
            _stopAfterFightAt = _clock.Elapsed;
        }
        else
            _visionStop = why;
    }
}
