namespace SekoBot.Bot;

internal sealed partial class VisionBrain
{
    /// <summary>
    /// What the brain does now, in words, for the side panel's status line (the user: "tamamen doğru bilgileri
    /// göstermeli"): its phase alone said "Mob topluyor" on a break, a trip, a look at the C window too.
    /// </summary>
    public string DoingText
    {
        get
        {
            if (Phase is BotPhase.Stopped or BotPhase.Dead or BotPhase.Recovering or BotPhase.Buffing)
                return Phase.ToTurkish();
            if (OnBreak)
                return "☕ Kısa mola veriliyor";
            if (_start != StartStep.Done)
                return _start == StartStep.Map ? "🗺 Başlangıç: M haritasında yer bulunuyor"
                    : _start == StartStep.Buff ? "🚀 Başlangıç: buff'lar basılıyor"
                    : "🚀 Başlangıç: karakter (C) ve envanter (I) pencerelerine bakılıyor";
            if (_trip != null)
                return "🚶 " + (_tripTo.Length > 0 ? char.ToUpper(_tripTo[0], Culture) + _tripTo[1..] : "Hedefe") + " yoldan gidiliyor";
            if (Looking)
                return _expStep > 0 ? "📈 EXP için karakter penceresine (C) bakılıyor" : "📋 Karakter / envanter penceresine bakılıyor";
            if (_lastItem != null)
                return "👁 Eşya alınıyor";
            return "👁 " + Phase.ToTurkish();
        }
    }

    private static readonly System.Globalization.CultureInfo Culture = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
}
