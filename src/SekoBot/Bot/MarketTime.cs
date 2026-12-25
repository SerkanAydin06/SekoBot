using System.Diagnostics;

namespace SekoBot.Bot;

/// <summary>Where the market watch's time goes, a shop: walked, clicked, waited for the window, read, closed (2026-12-25: some
/// 7 seconds a shop, while the way between them would allow one every three).</summary>
internal sealed class MarketTime
{
    internal static readonly TimeSpan TellEvery = TimeSpan.FromMinutes(10);
    private readonly Dictionary<string, (double Seconds, int Times)> _parts = [];
    private long _since = Stopwatch.GetTimestamp();
    private int _shops, _missed;

    public void Reset()
    {
        _parts.Clear();
        (_shops, _missed) = (0, 0);
        _since = Stopwatch.GetTimestamp();
    }

    /// <summary>What goes on until the result is disposed of counts as this.</summary>
    public Part In(string name) => new(this, name, Stopwatch.GetTimestamp());

    internal readonly struct Part(MarketTime of, string name, long from) : IDisposable
    {
        public void Dispose() => of.Add(name, Stopwatch.GetElapsedTime(from).TotalSeconds);
    }

    internal void Add(string name, double seconds)
    {
        var (had, times) = _parts.GetValueOrDefault(name);
        _parts[name] = (had + seconds, times + 1);
    }

    public void Read() => _shops++;
    public void Missed() => _missed++;

    /// <summary>The line for the log when its time has come; null: not yet.</summary>
    public string? Tell() => Stopwatch.GetElapsedTime(_since) is var gone && gone >= TellEvery ? Line(gone.TotalSeconds) : null;

    internal string? Line(double seconds)
    {
        string? line = _shops == 0 ? null : $"⏱ Pazar, dükkân başına {seconds / _shops:0.0} sn ({_shops} dükkân, {_missed} açılmayan tıklama): "
            + string.Join(" · ", _parts.OrderByDescending(p => p.Value.Seconds).Select(p => $"{p.Key} {p.Value.Seconds / _shops:0.0} ({p.Value.Times}×)"))
            + $" · diğer {Math.Max(0, seconds - _parts.Values.Sum(p => p.Seconds)) / _shops:0.0}";
        Reset();
        return line;
    }
}
