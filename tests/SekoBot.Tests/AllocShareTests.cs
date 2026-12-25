using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

public class AllocShareTests
{
    [Fact]
    public void What_is_thrown_away_most_is_named()
    {
        using var heard = new AllocShare();
        long kept = 0;
        for (int i = 0; i < 400 && !heard.Line().Contains("Decimal[]", StringComparison.Ordinal); i++)
        {
            kept += new decimal[20_000].Length;
            Thread.Sleep(5); // told a moment later, on another thread
        }
        Assert.True(kept > 0);
        Assert.Contains("Decimal[]", heard.Line(), StringComparison.Ordinal);
    }

    [Fact]
    public void Names_are_short() => Assert.Equal("Byte[] 2,0, List`1[Int32] 1,0".Replace(',', '.'),
        AllocShare.Line([new("System.Collections.Generic.List`1[System.Int32]", 1048576 * 10), new("System.Byte[]", 1048576 * 20)], 10).Replace(',', '.'));
}
