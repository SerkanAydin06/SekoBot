using System.Net;
using System.Net.Sockets;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class LogGapTests
{
    private static readonly DateTime Now = new(2027, 1, 2, 17, 5, 0);
    private static string At(string time, string text) => $"2027-01-02 [{time}] {text}";
    private static List<string> Bare(IEnumerable<string> lines) => [.. lines.Select(l => l.TrimEnd())];

    [Fact]
    public void What_the_computer_missed_comes_out_of_the_machines_own_log()
    {
        List<string> log = [At("15:20:56", "a"), At("15:20:57", "son"), At("15:20:57", "aynı saniyede"), At("16:50:00", "güncellendi"), At("17:04:00", "z")];
        Assert.Equal(log[2..], Bare(AllLogs.Missed(log, At("15:20:57", "son") + "\r\n", "Ali", Now)));
        // Its last line isn't in the file any more: the later ones.
        Assert.Equal(log[3..], Bare(AllLogs.Missed(log, At("15:30:00", "başka"), "Ali", Now)));
        Assert.Empty(AllLogs.Missed(log, log[^1], "Ali", Now));
        Assert.Empty(AllLogs.Missed(log, At("17:04:30", "daha yeni"), "Ali", Now));
    }

    [Fact]
    public void Not_what_is_older_than_a_day_nor_another_characters()
    {
        List<string> log = ["2026-12-31 [10:00:00] son", "2026-12-31 [11:00:00] çok eski", At("10:00:00", "👤 Veli: \"Profil1\" profiliyle oynuyor."), At("10:01:00", "Veli'nin"),
            At("12:00:00", "👤 Ali: \"Profil1\" profiliyle oynuyor."), At("12:01:00", "Ali'nin")];
        Assert.Equal(log[4..], Bare(AllLogs.Missed(log, log[0], "Ali", Now)));
        Assert.Empty(AllLogs.Missed(log[..4], log[0], "Ali", Now));
        Assert.Equal(["2026-12-31 [11:00:00] çok eski"], Bare(AllLogs.Missed(log[..2], log[0], "Ali", Now.AddDays(-2))));
        Assert.Empty(AllLogs.Missed(log[..2], log[0], "Ali", Now));
    }

    [Fact]
    public void The_waiting_lines_are_not_sent_twice()
    {
        string[] waiting = [At("15:00:00", "gitmişti") + "\r\n", At("16:00:00", "şimdi gitti") + "\r\n", At("17:05:00", "yeni") + "\r\n"];
        Assert.Equal(waiting[2..], AllLogs.StillWaiting(waiting, [waiting[1]], At("15:20:57", "son")));
    }

    [Fact]
    public async Task The_computer_tells_its_last_line_of_a_bot()
    {
        string folder = Directory.CreateTempSubdirectory("gunluk").FullName;
        using var stop = new CancellationTokenSource();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var serving = AllLogsNet.ServeAsync(listener, folder, stop.Token);
        try
        {
            using var line = new AllLogsNet.Line(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
            Assert.Null(line.LastThere("Ali"));
            line.Send(new BotNews("Ali", [At("15:20:56", "ilk") + "\r\n", At("15:20:57", "şu an son") + "\r\n"], null));
            Assert.Equal(At("15:20:57", "şu an son"), line.LastThere("Ali"));
            // The line goes on as before after it.
            line.Send(new BotNews("Ali", [At("15:20:58", "sonraki") + "\r\n"], null));
            Assert.Equal(At("15:20:58", "sonraki"), line.LastThere("Ali"));
        }
        finally
        {
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => serving);
            Directory.Delete(folder, true);
        }
    }
}
