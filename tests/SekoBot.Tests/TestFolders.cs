using System.Runtime.CompilerServices;
using SekoBot.Config;
using Xunit;

namespace SekoBot.Tests;

/// <summary>
/// The tests' data and temporary files in one folder of their own, taken away at the end: they wrote their errors into
/// the real %LOCALAPPDATA%\SekoBot\gunluk.txt (read as the bot's own errors) and left hundreds of files in the temp folder.
/// </summary>
internal static class TestFolders
{
    internal static readonly string Root = Path.Combine(Path.GetTempPath(), $"SekoBotTests-{Environment.ProcessId}-{Guid.NewGuid():N}");

    private static bool _used;

    /// <summary>Also called by the module initializer that runs before this one (they run in the files' order).</summary>
    [ModuleInitializer]
    internal static void Use()
    {
        if (_used)
            return;
        _used = true;
        string temp = Path.Combine(Root, "gecici");
        Directory.CreateDirectory(temp);
        Environment.SetEnvironmentVariable("TMP", temp);
        Environment.SetEnvironmentVariable("TEMP", temp);
        Environment.SetEnvironmentVariable(ProfileStore.FolderVariable, Path.Combine(Root, "veri"));
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            // A file still held open only leaves the folder behind.
            try { Directory.Delete(Root, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        };
    }
}

public class TestFoldersTests
{
    [Fact]
    public void The_tests_dont_write_into_the_users_own_data() =>
        Assert.StartsWith(TestFolders.Root, ProfileStore.Directory);
}
