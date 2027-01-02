using System.Reflection;
using System.Text.Json;
using SekoBot.Bot;
using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

[Collection("CharacterFolder")]
public class RunKeeperTests
{
    private static int Kills(string file) =>
        JsonSerializer.Deserialize<Dictionary<string, BotEngine.KeptMemoryRun>>(File.ReadAllText(file))!["seko"].Kills;

    [Fact]
    public void A_save_that_comes_late_does_not_bring_older_counts_back()
    {
        string file = Path.Combine(Path.GetTempPath(), "sekobot-run-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var keeper = new RunKeeper(file);
            keeper.AtOnce("seko", new() { Kills = 426 });
            keeper.AtOnce("seko", new() { Kills = 436 });
            keeper.Write(1, "seko", new() { Kills = 426 });
            Assert.Equal(436, Kills(file));
        }
        finally
        {
            File.Delete(file);
            File.Delete(file + ".lock");
        }
    }

    [Fact]
    public void What_was_counted_since_the_last_save_is_kept_when_the_bot_stops()
    {
        string file = Path.Combine(ProfileStore.Directory, "bellek-oturum.json"); // the tests' own folder
        Assert.False(File.Exists(file));
        Directory.CreateDirectory(ProfileStore.Directory);
        try
        {
            ItemBook.FilePath ??= Path.Combine(Path.GetTempPath(), "sekobot-test-items-" + Guid.NewGuid().ToString("N") + ".json");
            var engine = new BotEngine(new WindowInfo(0, 0, "test", 1920, 1080, false), new BotProfile { ScreenPlay = false }, _ => { });
            T Of<T>(string name) => (T)Field(name).GetValue(engine)!;
            FieldInfo Field(string name) => typeof(BotEngine).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
            void Stop() => typeof(BotEngine).GetMethod("KeepMemoryRunAtStop", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(engine, null);
            Of<SessionStats>("_session").Restore(436, 326_342, 1, 8681, 245, 0, TimeSpan.FromMinutes(41));
            Field("_sessionStarted").SetValue(engine, true);
            Stop();
            Assert.False(File.Exists(file)); // the character not known yet: what is on disk stays
            Field("_memRunFor").SetValue(engine, "seko");
            Stop();
            Assert.Equal(436, Kills(file));
        }
        finally
        {
            File.Delete(file);
            File.Delete(file + ".lock");
        }
    }
}
