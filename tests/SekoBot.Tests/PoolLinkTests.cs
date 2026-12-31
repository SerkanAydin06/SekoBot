using System.Text.Json;
using SekoBot.Config;
using SekoBot.Pool;
using Xunit;

namespace SekoBot.Tests;

public class PoolLinkTests
{
    /// <summary>Marked as protected, but not by this Windows (what a new installation finds in the old file).</summary>
    private static readonly string Foreign = "dpapi:" + Convert.ToBase64String(new byte[64]);

    [Fact]
    public void A_key_this_windows_cannot_open_is_lost_and_not_just_off()
    {
        var link = new PoolLink { Repo = "biri/havuz", Key = Foreign };
        Assert.True(link.KeyLost);
        Assert.False(link.Set);
    }

    [Fact]
    public void A_pool_that_works_or_was_never_set_is_not_lost()
    {
        var works = new PoolLink { Repo = "biri/havuz", Key = Secret.Protect("deneme") };
        Assert.True(works.Set);
        Assert.False(works.KeyLost);
        Assert.False(new PoolLink().KeyLost);
        Assert.False(new PoolLink { Repo = "biri/havuz" }.KeyLost); // no key written yet
        Assert.False(new PoolLink { Key = Foreign }.KeyLost); // turned off: the old key stays in the file
    }

    [Fact]
    public void A_lost_key_is_known_from_the_saved_file()
    {
        string file = JsonSerializer.Serialize(new PoolLink { Repo = "biri/havuz", Key = Foreign });
        Assert.DoesNotContain("KeyLost", file);
        Assert.True(JsonSerializer.Deserialize<PoolLink>(file)!.KeyLost);
    }
}
