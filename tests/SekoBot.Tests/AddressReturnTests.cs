using SekoBot.Native;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The game closed for a changed IP opens again only when the old IP is back and stays.</summary>
public class AddressReturnTests
{
    private static readonly DateTime T0 = new(2026, 11, 30, 20, 0, 0);
    private static readonly TimeSpan Steady = TimeSpan.FromMinutes(3);

    [Fact]
    public void A_new_address_is_not_the_old_one_back()
    {
        var back = new AddressReturn("1.1.1.1", Steady);
        Assert.False(back.Seen("2.2.2.2", T0));
        Assert.False(back.Seen("2.2.2.2", T0.AddMinutes(10)));
        Assert.Equal(DateTime.MinValue, back.BackSince);
    }

    [Fact]
    public void The_old_address_back_waits_until_it_stays()
    {
        var back = new AddressReturn("1.1.1.1", Steady);
        Assert.False(back.Seen("1.1.1.1", T0));
        Assert.False(back.Seen("1.1.1.1", T0.AddMinutes(2)));
        Assert.True(back.Seen("1.1.1.1", T0.AddMinutes(3)));
    }

    [Fact]
    public void An_address_going_back_and_forth_starts_the_wait_again()
    {
        var back = new AddressReturn("1.1.1.1", Steady);
        back.Seen("1.1.1.1", T0);
        Assert.False(back.Seen("2.2.2.2", T0.AddMinutes(2)));
        Assert.False(back.Seen("1.1.1.1", T0.AddMinutes(4)));
        Assert.True(back.Seen("1.1.1.1", T0.AddMinutes(7)));
    }

    [Fact]
    public void An_address_not_read_changes_nothing()
    {
        var back = new AddressReturn("1.1.1.1", Steady);
        Assert.False(back.Seen("", T0.AddMinutes(10)));
        back.Seen("1.1.1.1", T0);
        Assert.True(back.Seen("", T0.AddMinutes(3)));
    }
}
