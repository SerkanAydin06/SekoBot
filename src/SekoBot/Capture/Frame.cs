namespace SekoBot.Capture;

/// <summary>
/// One BGRA frame of the game's client area. Buffers are used again (<see cref="FrameStore"/>),
/// so a frame must be disposed exactly once by whoever owns it last.
/// </summary>
internal sealed class Frame : IDisposable
{
    private byte[]? _data;
    private readonly bool _pooled;

    public int Width { get; }
    public int Height { get; }
    public int Stride { get; }
    public long CreatedAt { get; } = System.Diagnostics.Stopwatch.GetTimestamp();
    public long Sequence { get; init; }

    /// <summary>False: only tells the game was drawn (its size); the picture wasn't copied, nobody looks at it.</summary>
    public bool HasPixels { get; private init; } = true;

    public byte[] Data => _data ?? throw new ObjectDisposedException(nameof(Frame));

    private Frame(int width, int height, byte[] data, bool pooled)
    {
        _pooled = pooled;
        Width = width;
        Height = height;
        Stride = width * 4;
        _data = data;
    }

    public static Frame Rent(int width, int height, long sequence) =>
        new(width, height, FrameStore.Rent(width * height * 4), true) { Sequence = sequence };

    public static Frame Blind(int width, int height, long sequence) => new(width, height, [], false) { Sequence = sequence, HasPixels = false };

    /// <summary>Test helper / small frames.</summary>
    public static Frame FromArray(int width, int height, byte[] data, long sequence = 0) =>
        new(width, height, data, false) { Sequence = sequence };

    /// <summary>Independent copy (own buffer) that outlives this frame.</summary>
    public Frame Clone()
    {
        var copy = Rent(Width, Height, Sequence);
        Buffer.BlockCopy(Data, 0, copy.Data, 0, Stride * Height);
        return copy;
    }

    public (byte B, byte G, byte R) Pixel(int x, int y)
    {
        int i = y * Stride + x * 4;
        var d = Data;
        return (d[i], d[i + 1], d[i + 2]);
    }

    public void Dispose()
    {
        var data = Interlocked.Exchange(ref _data, null);
        if (data != null && _pooled)
            FrameStore.Return(data);
    }
}

/// <summary>
/// The pictures' buffers (6 MB each, fourteen a second in the market), a few of the size in use kept. .NET's own store
/// empties itself at every clean-up while the computer's memory is nearly full: each picture was then new memory, which
/// brought on the next clean-up (2026-12-25, a market bot: 50 MB thrown away and three full clean-ups every second).
/// </summary>
internal static class FrameStore
{
    internal const int Most = 4;
    private static readonly Stack<byte[]> _kept = new();

    public static byte[] Rent(int size)
    {
        lock (_kept)
        {
            // Another size: the game's window changed.
            if (_kept.TryPeek(out var top) && top.Length != size)
                _kept.Clear();
            if (_kept.TryPop(out var had))
                return had;
        }
        return new byte[size];
    }

    public static void Return(byte[] data)
    {
        lock (_kept)
        {
            if (_kept.TryPeek(out var top) && top.Length != data.Length)
                _kept.Clear();
            if (_kept.Count < Most)
                _kept.Push(data);
        }
    }
}
