using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The lists' fixed columns: as wide as the list together, none narrower than its caption.</summary>
public class FixedColumnsTests
{
    [Theory]
    [InlineData(870)]
    [InlineData(630)]
    [InlineData(1250)]
    public void The_columns_fill_the_list_exactly(int room)
    {
        int[] design = [210, 210, 52, 96, 74, 120, 60, 76];
        int[] least = [40, 70, 50, 58, 56, 52, 64, 62];
        var widths = FixedColumns.Shares(design, room, least);
        Assert.Equal(room, widths.Sum());
        for (int i = 0; i < widths.Length - 1; i++)
            Assert.True(widths[i] >= Math.Min(least[i], design[i]) - 1, $"{i}: {widths[i]}");
    }

    [Fact]
    public void A_narrow_list_takes_the_room_from_the_wide_columns()
    {
        var widths = FixedColumns.Shares([300, 50], 200, [40, 50]);
        Assert.Equal(50, widths[1]);
        Assert.Equal(150, widths[0]);
    }
}
