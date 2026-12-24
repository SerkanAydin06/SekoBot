using System.Diagnostics;

namespace SekoBot.Bot;

/// <summary>
/// The game standing still: it draws nothing new for nearly two seconds or more (its clock alone changes every
/// second; 2026-12-25 02:00: the market's game stood for over twenty seconds with a shop open, its clock too; every click and key of that time came too late). Fed with each drawn picture.
/// </summary>
internal sealed class FreezeMeter
{
    /// <summary>From here on it counts as standing still; from <see cref="LongMs"/> on it is told in the log by itself.</summary>
    internal const int FromMs = 1800, LongMs = 8000;
    /// <summary>Longer than this it wasn't a freeze (the game closed, the window put away, the picture started anew).</summary>
    internal const int MostMs = 120_000;
    private long _last;
    private int _times;
    private double _allMs, _longestMs;

    /// <param name="ticks">When it was drawn (<see cref="Stopwatch.GetTimestamp"/>).</param>
    /// <returns>How long the game had stood still before this picture, when that was long.</returns>
    public double? Drawn(long ticks)
    {
        long last = Interlocked.Exchange(ref _last, ticks);
        double ms = last == 0 ? 0 : Stopwatch.GetElapsedTime(last, ticks).TotalMilliseconds;
        if (ms is < FromMs or > MostMs)
            return null;
        lock (this)
        {
            _times++;
            _lately.Enqueue((ticks, ms));
            if (_lately.Count > 1000)
                _lately.Dequeue();
            _allMs += ms;
            _longestMs = Math.Max(_longestMs, ms);
        }
        return ms >= LongMs ? ms : null;
    }

    private readonly Queue<(long End, double Ms)> _lately = [];

    /// <summary>How much of the last <paramref name="span"/> the game stood still, the freeze going on now too (0..1).</summary>
    public double Share(TimeSpan span, long now)
    {
        double all = StillMs(now) is >= FromMs and <= MostMs and var on ? on : 0;
        lock (this)
            all += _lately.Where(f => Stopwatch.GetElapsedTime(f.End, now) < span).Sum(f => f.Ms);
        return Math.Clamp(all / span.TotalMilliseconds, 0, 1);
    }

    private ulong _picture;

    /// <summary>Whether this picture differs from the one before: a machine's Windows hands on the same picture again and again
    /// while the game stands still (2026-12-25 02:15: "last drawn 14 ms ago", its clock not moving).</summary>
    public bool Differs(ReadOnlySpan<byte> pixels, int stride)
    {
        ulong sum = 14695981039346656037;
        for (int at = 0; at + stride <= pixels.Length; at += stride * 2)
            foreach (ulong part in System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ulong>(pixels.Slice(at, stride)))
                sum = (sum ^ part) * 1099511628211;
        bool other = sum != _picture;
        _picture = sum;
        return other;
    }

    /// <summary>Nothing drawn for so long, up to now (0: nothing drawn yet).</summary>
    public double StillMs(long ticks) => Interlocked.Read(ref _last) is > 0 and var last ? Math.Max(0, Stopwatch.GetElapsedTime(last, ticks).TotalMilliseconds) : 0;

    /// <summary>The picture is started anew: what comes next isn't compared with what was before.</summary>
    public void Restart() => Interlocked.Exchange(ref _last, 0);

    /// <summary>What was counted since the last time it was asked; empty: it never stood still.</summary>
    public string Take()
    {
        lock (this)
        {
            string line = _times == 0 ? "" : $"oyun {_times} kez dondu (toplam {_allMs / 1000:0} sn, en uzunu {_longestMs / 1000:0.0} sn)";
            (_times, _allMs, _longestMs) = (0, 0, 0);
            return line;
        }
    }
}
