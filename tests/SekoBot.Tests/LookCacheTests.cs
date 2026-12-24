using SekoBot.Bot;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

public class LookCacheTests
{
    private sealed class Counted(FakeMemory memory) : IMemorySource
    {
        public int Reads;
        public IReadOnlyList<MemoryRegion> Regions() => memory.Regions();
        public bool Read(long address, byte[] buffer, int count) { Reads++; return memory.Read(address, buffer, count); }
    }

    private static (FakeMemory, Counted, LookCache) New()
    {
        var memory = new FakeMemory();
        memory.Add(0x10000, 4096);
        var counted = new Counted(memory);
        return (memory, counted, new LookCache(counted));
    }

    [Fact]
    public void Small_reads_close_together_are_one_read_within_a_look()
    {
        var (memory, counted, cache) = New();
        memory.WriteLong(0x10010, 7);
        memory.WriteLong(0x10200, 8);
        cache.Begin();
        Assert.True(cache.TryReadInt64(0x10010, out long a) && cache.TryReadInt64(0x10200, out long b) && (a, b) == (7, 8));
        Assert.Equal(1, counted.Reads);
        cache.End();
    }

    [Fact]
    public void The_next_look_reads_anew()
    {
        var (memory, _, cache) = New();
        memory.WriteLong(0x10010, 7);
        cache.Begin();
        cache.TryReadInt64(0x10010, out _);
        cache.End();
        memory.WriteLong(0x10010, 9);
        Assert.True(cache.TryReadInt64(0x10010, out long outside) && outside == 9); // between looks: straight from the game
        cache.Begin();
        Assert.True(cache.TryReadInt64(0x10010, out long now) && now == 9);
    }

    [Fact]
    public void Over_a_blocks_edge_and_in_a_piece_smaller_than_a_block_it_still_reads()
    {
        var (memory, _, cache) = New();
        memory.Add(0x20100, 32); // the block round it can't be read
        memory.WriteLong(0x20108, 5);
        memory.WriteLong(0x10000 + LookCache.Block - 4, 6);
        cache.Begin();
        Assert.True(cache.TryReadInt64(0x20108, out long small) && small == 5);
        Assert.True(cache.TryReadInt64(0x10000 + LookCache.Block - 4, out long over) && over == 6);
        Assert.False(cache.TryReadInt64(0x30000, out _));
    }

    [Fact]
    public void The_same_bag_list_again_brings_nothing_in()
    {
        var picked = new PickedItems("deneme-ayni-liste-");
        var first = new List<InventoryItem> { new(CharacterProgress.FirstBagSlot, 10, 1, null) };
        picked.Update(first, true, (Func<InventoryItem, bool>?)null);
        var second = new List<InventoryItem>(first) { new(CharacterProgress.FirstBagSlot + 1, 11, 1, null) };
        picked.Update(second, true, (Func<InventoryItem, bool>?)null);
        Assert.Single(picked.CameIn);
        picked.Update(second, true, (Func<InventoryItem, bool>?)null);
        Assert.Empty(picked.CameIn);
        Assert.Empty(picked.Gained);
        picked.Update(first, true, (Func<InventoryItem, bool>?)null);
        picked.Update(second, true, (Func<InventoryItem, bool>?)null);
        Assert.Single(picked.CameIn);
    }
}
