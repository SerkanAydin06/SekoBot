namespace SekoBot.Bot;

/// <summary>What the farming time goes on, added up out of what the bot says it is doing (the user 2026-12-24: to see whether a
/// change was worth it). Minutes since PARDUS started or the character changed; the computer that shows every bot puts them into hours (<see cref="Growth"/>).</summary>
internal sealed class TimeUse
{
    internal enum Kind { Fight, Gather, Walk, Loot, Wait, Trip, Other }
    internal static readonly string[] Names = ["Dövüş", "Mob toplama", "Yürüme", "Eşya alma", "Bekleme", "Satış, yol", "Diğer"];
    /// <summary>A longer time between two looks isn't counted (the game or the bot stood).</summary>
    internal const double MostStepSec = 5;
    internal const double TellEveryMin = 60;

    private readonly double[] _minutes = new double[Names.Length], _told = new double[Names.Length];
    private TimeSpan? _last;
    private string _whose = "";

    /// <summary>Another character plays now: its minutes begin at nothing (2027-01-02 02:13, the accounts taking turns: the
    /// second one's first 4 minutes were told with the 20 of the one before it). An unread name ("") changes nothing.</summary>
    public void Whose(string character)
    {
        if (character.Length == 0 || character == _whose)
            return;
        if (_whose.Length > 0)
        {
            lock (_minutes)
                Array.Clear(_minutes);
            Array.Clear(_told);
            _last = null;
        }
        _whose = character;
    }

    /// <summary>The time since the last look went on <paramref name="kind"/>. Returns the hour's summary when one is full.</summary>
    public string? Tick(TimeSpan now, Kind kind)
    {
        double sec = _last is { } last ? (now - last).TotalSeconds : 0;
        _last = now;
        if (sec is <= 0 or > MostStepSec)
            return null;
        lock (_minutes)
            _minutes[(int)kind] += sec / 60;
        double[] hour = [.. _minutes.Zip(_told, (a, b) => a - b)];
        double all = hour.Sum();
        if (all < TellEveryMin)
            return null;
        Array.Copy(_minutes, _told, _told.Length);
        return "⏱ Son 1 saatlik farm: " + string.Join(", ", hour.Select((m, i) => (Name: Names[i], Share: m / all * 100)).Where(k => k.Share >= 0.5)
            .OrderByDescending(k => k.Share).Select(k => $"{k.Name.ToLower(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"))} %{k.Share:0}")) + ".";
    }

    /// <summary>The bot stands: the time until it goes on isn't counted.</summary>
    public void Pause() => _last = null;

    public double[] Minutes { get { lock (_minutes) return [.. _minutes.Select(m => Math.Round(m, 2))]; } }

    /// <summary>Which kind the words of the status line are.</summary>
    internal static Kind Of(string doing, BotPhase phase, bool engineBusy)
    {
        bool Has(params string[] words) => words.Any(w => doing.Contains(w, StringComparison.OrdinalIgnoreCase));
        if (engineBusy)
            return Has("satış", "satıcı", "yol", "dönül", "gidil") ? Kind.Trip : Kind.Other;
        if (Has("Kayıtlı farm alanına"))
            return Kind.Trip;
        if (Has("grubu toplan"))
            return Kind.Gather;
        if (Has("mob kesiliyor"))
            return Kind.Fight;
        if (Has("eşyaya gidil", "eşya alın", "Eşyanın yanındaki"))
            return Kind.Loot;
        if (Has("Mob bekleniyor", "yerinde bekleniyor"))
            return Kind.Wait;
        if (Has("Moba yürü", "Alana dönül"))
            return Kind.Walk;
        if (Has("Can ", "İksir", "mola", "atmak", "öldü", "oyuncunun", "Konum"))
            return Kind.Other;
        return phase switch
        {
            BotPhase.Fighting => Kind.Fight, BotPhase.Looting => Kind.Loot, BotPhase.Searching => Kind.Wait, BotPhase.Gathering => Kind.Gather,
            BotPhase.Moving or BotPhase.Turning => Kind.Walk, BotPhase.Returning => Kind.Trip, _ => Kind.Other,
        };
    }
}
