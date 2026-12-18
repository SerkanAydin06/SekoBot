using SekoBot.Update;
using Xunit;

namespace SekoBot.Tests;

public class UpdateStartTests
{
    [Fact]
    public void The_update_service_can_be_made()
    {
        // 2026-12-18: its HttpClient was made with a timeout that was still zero; PARDUS closed right away on start.
        Assert.Equal(TimeSpan.FromMinutes(10), UpdateService.DownloadMost);
        var client = (HttpClient?)typeof(UpdateService).GetField("Client", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null);
        Assert.Equal(TimeSpan.FromMinutes(10), client!.Timeout);
    }
}
