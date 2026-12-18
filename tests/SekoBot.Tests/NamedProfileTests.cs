using SekoBot.Config;
using Xunit;

namespace SekoBot.Tests;

[Collection("Profiles")]
public class NamedProfileTests
{
    private static void InFolder(Action run)
    {
        string folder = Path.Combine(Path.GetTempPath(), "sekobot-profiller-" + Guid.NewGuid().ToString("N"));
        string old = NamedProfiles.Folder;
        NamedProfiles.Folder = folder;
        NamedProfiles.Reset();
        try { run(); }
        finally
        {
            NamedProfiles.Folder = old;
            NamedProfiles.Reset();
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void The_first_start_makes_Profil1_from_the_settings_in_use_and_another_computer_plays_with_it()
    {
        InFolder(() =>
        {
            var here = new BotProfile { PullMaxMobs = 14, LootEquipmentMinGold = 3000, TelegramChatId = "1", UsbBoardKeys = true };
            Assert.True(NamedProfiles.Begin(here));
            Assert.Equal(NamedProfiles.FirstName, here.ActiveProfile);
            Assert.Equal([NamedProfiles.FirstName], NamedProfiles.All());
            Assert.DoesNotContain("TelegramChatId", File.ReadAllText(NamedProfiles.PathOf(NamedProfiles.FirstName)));

            NamedProfiles.Reset(); // another PARDUS: its own settings, the same profile folder
            var there = new BotProfile { PullMaxMobs = 6, TelegramChatId = "2", UsbBoardKeys = false };
            Assert.True(NamedProfiles.Begin(there));
            Assert.Equal(14, there.PullMaxMobs);
            Assert.Equal(3000, there.LootEquipmentMinGold);
            Assert.Equal("2", there.TelegramChatId); // this computer's own
            Assert.False(there.UsbBoardKeys);
        });
    }

    [Fact]
    public void A_change_on_one_PARDUS_comes_to_the_other_and_a_new_profile_is_its_own()
    {
        InFolder(() =>
        {
            var two = new BotProfile();
            NamedProfiles.Begin(two);
            // Another PARDUS (another computer, through the pool) changes the profile.
            var other = new BotProfile { PullMaxMobs = 9 };
            File.WriteAllText(NamedProfiles.PathOf(NamedProfiles.FirstName), NamedProfiles.ToJson(other));
            Assert.True(NamedProfiles.Waiting(two));
            two.PullMaxMobs = 20; // changed before it saw: the other's change wins, this one is not written over it
            NamedProfiles.Keep(two);
            Assert.True(NamedProfiles.Take(two));
            Assert.Equal(9, two.PullMaxMobs);
            Assert.False(NamedProfiles.Waiting(two));

            two.PullMaxMobs = 4;
            NamedProfiles.Use("Balık", two);
            Assert.Equal(["Balık", NamedProfiles.FirstName], NamedProfiles.All());
            two.PullMaxMobs = 5;
            NamedProfiles.Keep(two);
            NamedProfiles.Use(NamedProfiles.FirstName, two);
            Assert.Equal(9, two.PullMaxMobs);
            NamedProfiles.Use("Balık", two);
            Assert.Equal(5, two.PullMaxMobs);
            Assert.True(NamedProfiles.Delete("Balık"));
            Assert.Equal([NamedProfiles.FirstName], NamedProfiles.All());
        });
    }
}
