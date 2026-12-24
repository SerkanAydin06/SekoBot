using SekoBot.Config;
using Xunit;

namespace SekoBot.Tests;

[Collection("CharacterFolder")] // the character files' folder is changed here too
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

    [Fact]
    public void What_a_character_learned_stays_its_own_not_the_profiles()
    {
        InFolder(() =>
        {
            string chars = Path.Combine(Path.GetTempPath(), "sekobot-karakter-" + Guid.NewGuid().ToString("N"));
            string old = CharacterSettings.Folder;
            CharacterSettings.Folder = chars;
            try
            {
                var here = new BotProfile { PullMaxMobs = 14, PullLearned = new() { ["c2"] = 10 } };
                NamedProfiles.Begin(here);
                Assert.DoesNotContain("PullLearned", File.ReadAllText(NamedProfiles.PathOf(NamedProfiles.FirstName)));
                // The character that was playing here keeps what it had; it is written to its own file.
                Assert.True(CharacterSettings.LoadLearned("Biri", here, wasPlayingHere: true));
                Assert.Equal(10, here.PullLearned["c2"]);
                // Another character on the same profile starts fresh, then learns its own.
                Assert.False(CharacterSettings.LoadLearned("Oteki", here, wasPlayingHere: false));
                Assert.Empty(here.PullLearned);
                Assert.Equal(14, here.PullMaxMobs); // the profile's setting stays
                here.PullLearned = new() { ["c2"] = 4 };
                CharacterSettings.SaveLearned("Oteki", here);
                // Back to the first: its 10, not the other's 4.
                Assert.True(CharacterSettings.LoadLearned("Biri", here, wasPlayingHere: false));
                Assert.Equal(10, here.PullLearned["c2"]);
                // A file cut off (the computer switched off): put aside, what is learned is written again.
                File.WriteAllText(Path.Combine(chars, "Biri.json"), "\0\0\0\0");
                Assert.True(CharacterSettings.LoadLearned("Biri", here, wasPlayingHere: true));
                Assert.True(File.Exists(Path.Combine(chars, "Biri.json.bozuk")));
                here.PullLearned = [];
                Assert.True(CharacterSettings.LoadLearned("Biri", here, wasPlayingHere: false));
                Assert.Equal(10, here.PullLearned["c2"]);
                // A profile file from elsewhere with learned values in it doesn't change them.
                File.WriteAllText(NamedProfiles.PathOf(NamedProfiles.FirstName), "{\"PullLearned\":{\"c2\":3},\"PullMaxMobs\":12}");
                NamedProfiles.Take(here);
                Assert.Equal(10, here.PullLearned["c2"]);
                Assert.Equal(12, here.PullMaxMobs);
            }
            finally
            {
                CharacterSettings.Folder = old;
                try { Directory.Delete(chars, true); } catch (IOException) { }
            }
        });
    }
}
