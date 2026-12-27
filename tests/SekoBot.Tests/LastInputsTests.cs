using SekoBot.Input;
using Xunit;

namespace SekoBot.Tests;

public class LastInputsTests
{
    [Fact]
    public void Tells_what_was_sent_lately_oldest_first()
    {
        var now = new DateTime(2040, 1, 1, 12, 0, 0, DateTimeKind.Utc); // ahead of what other tests send
        LastInputs.Note("Z", now.AddSeconds(-9));
        LastInputs.Note("sağ tık 640;410", now.AddSeconds(-2));
        LastInputs.Note("Enter", now.AddSeconds(-0.5));
        Assert.Equal($"sağ tık 640;410 {2.0:0.0} sn, Enter {0.5:0.0} sn", LastInputs.Tell(TimeSpan.FromSeconds(5), now));
        Assert.Equal("", LastInputs.Tell(TimeSpan.FromSeconds(1), now.AddHours(1)));
    }
}
