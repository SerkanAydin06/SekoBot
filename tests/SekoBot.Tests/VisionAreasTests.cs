using System.Runtime.CompilerServices;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The farm areas kept by name (GÖRÜNTÜ mode).</summary>
public class VisionAreasTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "sekobot-alanlar-" + Environment.ProcessId);

    /// <summary>The tests never touch the real areas: a folder of their own.</summary>
    [ModuleInitializer]
    internal static void OwnFolder() => VisionAreas.Folder = Path.Combine(Root, "veri", "alanlar");

    private static readonly object Gate = new();

    [Fact]
    public void The_area_kept_before_becomes_the_first_named_one_new_names_are_chosen_and_deleted()
    {
        lock (Gate)
        {
            string data = Path.Combine(Root, "deneme-" + Guid.NewGuid().ToString("N"));
            string before = VisionAreas.Folder;
            try
            {
                Directory.CreateDirectory(data);
                File.WriteAllText(Path.Combine(data, "gorunum-alan.bin"), "eski");
                File.WriteAllText(Path.Combine(data, "gorunum-alan-yeri.json"), "{}");
                VisionAreas.Folder = Path.Combine(data, "alanlar");
                // The one area of before: "Alan 1", chosen.
                Assert.Equal(VisionAreas.FirstName, VisionAreas.Selected);
                Assert.True(VisionAreas.Recorded(VisionAreas.FirstName));
                Assert.False(File.Exists(Path.Combine(data, "gorunum-alan.bin")));
                // A new one: chosen, not recorded yet (recorded where the bot is next).
                VisionAreas.Select("  Yılan / Vadisi  ");
                Assert.Equal("Yılan  Vadisi", VisionAreas.Selected);
                Assert.False(VisionAreas.Recorded("Yılan  Vadisi"));
                Assert.Equal([VisionAreas.FirstName, "Yılan  Vadisi"], VisionAreas.Names());
                // Kept across a restart.
                VisionAreas.Folder = Path.Combine(data, "alanlar");
                Assert.Equal("Yılan  Vadisi", VisionAreas.Selected);
                // The chosen one deleted: another chosen; the first kept.
                File.WriteAllText(VisionAreas.BinPath("Yılan  Vadisi"), "x");
                VisionAreas.Delete("Yılan  Vadisi");
                Assert.Equal(VisionAreas.FirstName, VisionAreas.Selected);
                Assert.Equal([VisionAreas.FirstName], VisionAreas.Names());
            }
            finally
            {
                VisionAreas.Folder = before;
                try { Directory.Delete(data, true); } catch (IOException) { }
            }
        }
    }

    [Fact]
    public void A_name_is_made_fit_for_a_file()
    {
        Assert.Null(VisionAreas.Clean("   "));
        Assert.Null(VisionAreas.Clean("secili"));
        Assert.Equal("Orman", VisionAreas.Clean(" Orman. "));
        Assert.Equal("ab", VisionAreas.Clean("a:b?"));
        Assert.Equal(40, VisionAreas.Clean(new string('x', 60))!.Length);
    }
}
