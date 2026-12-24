namespace SekoBot.Memory;

/// <summary>
/// Many small reads of one look at the game made few: the first small read of a place brings the whole block round it, the
/// others there are served from it. (2026-12-24: 600 reads a look, 16 looks a second, each a call into Windows — a quarter
/// of what PARDUS cost.) Only within one look, on the thread that began it: nothing older is ever given back.
/// </summary>
internal sealed class LookCache(IMemorySource memory) : IMemorySource
{
    /// <summary>A power of two well under a page (4096): a block never reaches into memory that can't be read when its place can.</summary>
    internal const int Block = 1024;
    internal const int Small = 64;
    /// <summary>At most this many blocks are kept for one look (512 KB).</summary>
    internal const int Most = 512;

    private readonly Dictionary<long, byte[]?> _blocks = [];
    private readonly List<byte[]> _spare = [];
    private int _used, _thread;

    public void Begin()
    {
        _blocks.Clear();
        _used = 0;
        _thread = Environment.CurrentManagedThreadId;
    }

    public void End()
    {
        _thread = 0;
        _blocks.Clear();
        _used = 0;
    }

    public IReadOnlyList<MemoryRegion> Regions() => memory.Regions();

    public bool Read(long address, byte[] buffer, int count)
    {
        long at = address & ~(long)(Block - 1);
        int from = (int)(address - at);
        if (_thread == 0 || count is <= 0 or > Small || from + count > Block || Environment.CurrentManagedThreadId != _thread)
            return memory.Read(address, buffer, count);
        if (!_blocks.TryGetValue(at, out byte[]? block))
        {
            if (_used < Most)
            {
                if (_used == _spare.Count)
                    _spare.Add(new byte[Block]);
                block = _spare[_used];
                if (memory.Read(at, block, Block))
                    _used++;
                else
                    block = null;
            }
            _blocks[at] = block;
        }
        if (block == null)
            return memory.Read(address, buffer, count);
        Buffer.BlockCopy(block, from, buffer, 0, count);
        return true;
    }
}
