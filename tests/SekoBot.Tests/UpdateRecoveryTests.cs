using SekoBot.Bot;
using SekoBot.UI;
using SekoBot.Update;
using Xunit;

namespace SekoBot.Tests;

public class UpdateRecoveryTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData(200, true)]
    [InlineData(400, false)]
    public void Unchanged_or_unreadable_stock_blocks_another_purchase(int? observed, bool pending)
    {
        Assert.Equal(pending, BotEngine.StockStillPending(200, observed));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Interrupted_checks_report_a_reason(bool cancelled)
    {
        var result = UpdateService.Interrupted(cancelled);
        Assert.Null(result.Update);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Fact]
    public void Two_downloads_do_not_share_a_staging_file()
    {
        string target = Path.Combine(Path.GetTempPath(), "SekoBot.exe");
        string first = UpdateService.DownloadPath(target);
        Assert.Equal(Path.GetDirectoryName(target), Path.GetDirectoryName(first));
        Assert.NotEqual(first, UpdateService.DownloadPath(target));
    }

    [Theory]
    [InlineData(true, 10, true)]   // still waiting to go on: kept as running, in its own mode
    [InlineData(true, 30, false)]  // too old: forgotten
    [InlineData(false, 10, false)] // stopped by the user before: stays stopped
    public void A_second_update_keeps_work_that_has_not_started_again(bool before, int minutes, bool running)
    {
        var now = DateTime.Now;
        var notes = new Dictionary<string, MainForm.WorkBeforeUpdate>
        {
            ["Ali"] = new() { Running = before, Mode = 1, At = now.AddMinutes(-minutes) }
        };
        MainForm.NoteWork(notes, "Ali", new() { Running = false, Mode = 0, At = now });
        Assert.Equal(running, notes["Ali"].Running);
        Assert.Equal(running ? 1 : 0, notes["Ali"].Mode);
        Assert.Equal(now, notes["Ali"].At);
    }

    [Fact]
    public void Only_the_character_whose_work_goes_on_is_told_to_wait_for_it()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        var now = DateTime.Now;
        Assert.False(MainForm.WaitsToGoOn(path, "Ali", now));
        try
        {
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, MainForm.WorkBeforeUpdate>
            {
                ["Ali"] = new() { Running = true, At = now }, ["Can"] = new() { Running = false, At = now },
                ["Eski"] = new() { Running = true, At = now.AddHours(-1) },
            }));
            Assert.Equal([true, false, false, false], new[] { "Ali", "Can", "Eski", "Yok" }.Select(c => MainForm.WaitsToGoOn(path, c, now)));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Failed_resume_retries_but_concurrent_and_completed_attempts_do_not_start_twice()
    {
        string dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "resume.json");
        try
        {
            var now = DateTime.Now;
            SharedFile.Update<Dictionary<string, MainForm.WorkBeforeUpdate>>(path,
                notes => notes["Ali"] = new() { Running = true, Mode = 1, At = now });
            int starts = 0;
            MainForm.TryResume(path, "Ali", now, work =>
            {
                starts++;
                MainForm.TryResume(path, "Ali", now, _ => throw new InvalidOperationException("duplicate"));
                return false;
            });
            MainForm.TryResume(path, "Ali", now.AddSeconds(6), work => { starts++; return true; });
            MainForm.TryResume(path, "Ali", now.AddSeconds(12), work => { starts++; return true; });
            Assert.Equal(2, starts);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
