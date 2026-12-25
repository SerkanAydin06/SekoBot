using SekoBot.Capture;
using Xunit;

namespace SekoBot.Tests;

public class FrameStoreTests
{
    // Sizes no other test takes (they run side by side).
    [Fact]
    public void A_picture_given_back_is_used_again_and_one_in_use_is_not()
    {
        for (int i = 0; ; i++)
        {
            var first = Frame.Rent(1237, 11, 1);
            var data = first.Data;
            var second = Frame.Rent(1237, 11, 2);
            Assert.NotSame(data, second.Data);
            Assert.Equal(1237 * 11 * 4, data.Length);
            first.Dispose();
            first.Dispose(); // once only: not handed out twice
            var third = Frame.Rent(1237, 11, 3);
            var fourth = Frame.Rent(1237, 11, 4);
            Assert.NotSame(third.Data, fourth.Data);
            bool again = ReferenceEquals(third.Data, data) || ReferenceEquals(fourth.Data, data);
            second.Dispose();
            third.Dispose();
            fourth.Dispose();
            if (again)
                return;
            Assert.True(i < 20, "never used again"); // another test's size may have emptied the store
        }
    }

    [Fact]
    public void Another_size_gets_its_own_buffer()
    {
        using var small = Frame.Rent(9, 7, 1);
        using var big = Frame.Rent(19, 7, 1);
        Assert.Equal((9 * 7 * 4, 19 * 7 * 4), (small.Data.Length, big.Data.Length));
    }
}
