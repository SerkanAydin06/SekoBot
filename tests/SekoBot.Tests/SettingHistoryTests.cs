using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

[Collection("CharacterFolder")]
public class SettingHistoryTests
{
    private static readonly DateTime Now = new(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc);

    private static void InFolder(Action run)
    {
        string old = NamedProfiles.Folder;
        NamedProfiles.Folder = Path.Combine(Directory.CreateTempSubdirectory("gecmis").FullName, "profiller");
        NamedProfiles.Reset();
        try { run(); }
        finally { NamedProfiles.Folder = old; NamedProfiles.Reset(); }
    }

    private static BotProfile Profile() => new() { PullMaxMobs = 15, FleeAtHp = 0.3, LootPick = [1, 2, 3], MarketWanted = [new() { Name = "Hamur", MaxPrice = 70000, BuyMost = 500, Bought = 3 }] };

    [Fact]
    public void What_changed_is_told_in_words()
    {
        var p = Profile();
        string before = NamedProfiles.ToJson(p);
        (p.PullMaxMobs, p.FleeAtHp, p.Attack, p.LootPick) = (20, 0.35, !p.Attack, [2, 3, 4, 5]);
        p.Keys.Pickup = Keys.X;
        p.MarketWanted[0].Bought = 90; // grows by itself
        var changes = SettingHistory.Differences(before, NamedProfiles.ToJson(p));
        string Of(string name) => SettingHistory.Words(changes.Single(c => c.Name == name));
        Assert.Equal(5, changes.Count);
        Assert.Equal("15 → 20", Of("PullMaxMobs"));
        Assert.Equal("%30 → %35", Of("FleeAtHp"));
        Assert.Matches("^(açık → kapalı|kapalı → açık)$", Of("Attack"));
        Assert.Matches("^eklendi: .+, .+ · çıkarıldı: ", Of("LootPick"));
        Assert.Contains("\"X\"", Of("Keys.Pickup"));
        p.MarketWanted[0].MaxPrice = 80000;
        Assert.Contains("Hamur ≤ 80.000, en çok 500 tane al", SettingHistory.Line([.. SettingHistory.Differences(before, NamedProfiles.ToJson(p)).Where(c => c.Name == "MarketWanted")]));
    }

    [Fact]
    public void The_stat_chosen_is_told_by_its_name()
    {
        string With(StatKind first) => NamedProfiles.ToJson(new() { StatFirst = (int)first });
        string Told(StatKind from, StatKind to) => SettingHistory.Words(Assert.Single(SettingHistory.Differences(With(from), With(to))));
        Assert.Equal("seçilmedi → Saldırı (STR)", Told(StatKind.None, StatKind.Attack));
        Assert.Equal($"Saldırı (STR) → {SekoBot.Bot.PointPlan.Name(StatKind.Hp)}", Told(StatKind.Attack, StatKind.Hp));
    }

    [Fact]
    public void One_change_is_put_back_and_the_rest_stays()
    {
        var p = Profile();
        string before = NamedProfiles.ToJson(p);
        (p.PullMaxMobs, p.LootPick) = (20, [2, 3, 4]);
        p.Keys.Pickup = Keys.X;
        var changes = SettingHistory.Differences(before, NamedProfiles.ToJson(p));
        p.LootPick.Add(9); // later
        foreach (string name in new[] { "LootPick", "Keys.Pickup" })
            NamedProfiles.Apply(SettingHistory.Undone(NamedProfiles.ToJson(p), changes.Single(c => c.Name == name)), p);
        Assert.Equal([1, 2, 3, 9], p.LootPick.Order());
        Assert.Equal(20, p.PullMaxMobs);
        Assert.Equal(new BotProfile().Keys.Pickup, p.Keys.Pickup);
        Assert.Equal(3, Assert.Single(p.MarketWanted).Bought);
    }

    [Fact]
    public void Changes_close_together_are_one_and_one_undone_at_once_is_none()
    {
        InFolder(() =>
        {
            string With(int mobs, params int[] pick) => NamedProfiles.ToJson(new() { PullMaxMobs = mobs, LootPick = [.. pick] });
            SettingHistory.Record("P", With(10, 1), With(11, 1), "PC", "Ali", Now);
            SettingHistory.Record("P", With(11, 1), With(14, 1, 2), "PC", "Ali", Now.AddMinutes(1));
            SettingHistory.Record("P", With(14, 1, 2), With(14, 1), "PC", "Ali", Now.AddMinutes(2));
            Assert.Equal("10 → 14", SettingHistory.Words(Assert.Single(Assert.Single(SettingHistory.Load()).Changes)));
            SettingHistory.Record("P", With(14), With(15), "LAPTOP", "Can", Now.AddMinutes(2));
            SettingHistory.Record("P", With(15), With(16), "PC", "Ali", Now.AddMinutes(9));
            Assert.Equal(["15 → 16", "14 → 15", "10 → 14"], SettingHistory.Load().Select(e => SettingHistory.Words(e.Changes[0])));
            SettingHistory.Record("P", With(16), With(15), "PC", "Ali", Now.AddMinutes(10));
            Assert.Equal(2, SettingHistory.Load().Count);
        });
    }

    [Fact]
    public void Saving_the_profile_writes_it_down()
    {
        InFolder(() =>
        {
            var p = Profile();
            NamedProfiles.Begin(p);
            Assert.Empty(SettingHistory.Load());
            p.PullMaxMobs = 22;
            NamedProfiles.Keep(p);
            var entry = Assert.Single(SettingHistory.Load());
            Assert.Equal((NamedProfiles.FirstName, "PullMaxMobs"), (entry.Profile, Assert.Single(entry.Changes).Name));
            p.MarketWanted[0].Bought = 50;
            NamedProfiles.Keep(p);
            Assert.Single(Assert.Single(SettingHistory.Load()).Changes);
        });
        Assert.EndsWith(SettingHistory.FileName, SettingHistory.File);
        Assert.NotNull(SekoBot.Pool.PoolFiles.RuleOf(SettingHistory.FileName));
    }

    [Fact]
    public void Every_name_told_is_a_setting()
    {
        foreach (string name in SettingHistory.Titles.Keys.Where(n => !n.Contains('.')))
            Assert.NotNull(typeof(BotProfile).GetProperty(name));
    }
}
