using System.Text;
using System.Text.Json.Nodes;
using SekoBot.Bot;
using SekoBot.Pool;
using Xunit;

namespace SekoBot.Tests;

public class MarketPoolTests
{
    private static string Shop(int id, string seen, string owner = "x") =>
        $$"""{"id":{{id}},"owner":"{{owner}}","seen":"{{seen}}","items":[]}""";

    private static byte[] Book(params string[] shops) =>
        Encoding.UTF8.GetBytes($$"""{"map":"shop","saved":"2026-12-18T10:00:00+03:00","shops":[{{string.Join(",", shops)}}],"all":[]}""");

    [Fact]
    public void Two_computers_readings_come_together_the_later_reading_kept_and_a_closed_shop_stays_out()
    {
        var b = Book(Shop(1, "2026-12-18T08:00:00+03:00"), Shop(2, "2026-12-18T08:00:00+03:00"), Shop(3, "2026-12-18T08:00:00+03:00"));
        // Here: shop 1 read again, shop 3 closed. There: shop 2 read again, shop 4 new, shop 1 read earlier.
        var l = Book(Shop(1, "2026-12-18T09:00:00+03:00", "here"), Shop(2, "2026-12-18T08:00:00+03:00"));
        var r = Book(Shop(1, "2026-12-18T08:30:00+03:00", "there"), Shop(2, "2026-12-18T09:30:00+03:00", "there"),
                     Shop(3, "2026-12-18T08:00:00+03:00"), Shop(4, "2026-12-18T09:10:00+03:00", "there"));
        var merged = JsonNode.Parse(MarketMerge.Merge(b, l, r)!)!;
        var shops = merged["shops"]!.AsArray().Select(s => ((int)s!["id"]!, (string)s["owner"]!)).ToList();
        Assert.Equal([(1, "here"), (2, "there"), (4, "there")], shops);
    }

    [Fact]
    public void Price_history_days_from_both_computers_are_kept()
    {
        var l = Encoding.UTF8.GetBytes("""{"Kılıç+0":[{"day":"2026-12-17","min":1},{"day":"2026-12-18","min":2}]}""");
        var r = Encoding.UTF8.GetBytes("""{"Kılıç+0":[{"day":"2026-12-16","min":5},{"day":"2026-12-18","min":9}],"Yay+0":[{"day":"2026-12-18","min":3}]}""");
        var merged = JsonNode.Parse(MarketMerge.Merge(null, l, r)!)!;
        Assert.Equal(["2026-12-17", "2026-12-18", "2026-12-16"], merged["Kılıç+0"]!.AsArray().Select(d => (string)d!["day"]!));
        Assert.Equal(2, (int)merged["Kılıç+0"]![1]!["min"]!);
        Assert.NotNull(merged["Yay+0"]);
    }

    [Fact]
    public void The_market_folders_of_every_server_are_pooled()
    {
        Assert.Equal(PoolKind.Market, PoolFiles.RuleOf("pazar/Tuva/pazar-shop.json")?.Kind);
        Assert.Equal(PoolKind.Market, PoolFiles.RuleOf("pazar/Yakamoz/pazar-gecmis-shop.json")?.Kind);
        Assert.Null(PoolFiles.RuleOf("pazar/Tuva/pazar-shop.html"));
        Assert.Equal(PoolKind.Settings, PoolFiles.RuleOf("profiller/Profil1.json")?.Kind);
        string root = Path.Combine(Path.GetTempPath(), "sekobot-pool-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "pazar", "Tuva"));
            File.WriteAllText(Path.Combine(root, "pazar", "Tuva", "pazar-shop.json"), "{}");
            File.WriteAllText(Path.Combine(root, "pazar", "Tuva", "pazar-shop.csv"), "");
            Assert.Contains("pazar/Tuva/pazar-shop.json", PoolFiles.Local(root));
            Assert.DoesNotContain("pazar/Tuva/pazar-shop.csv", PoolFiles.Local(root));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Shops_another_computer_read_come_into_the_list_in_memory_and_are_not_written_over()
    {
        string folder = Path.Combine(Path.GetTempPath(), "sekobot-market-" + Guid.NewGuid().ToString("N"));
        try
        {
            var here = MarketBook.Load(folder, "shop");
            here.Save(folder);
            // The pool brings another computer's reading.
            var later = DateTime.Now.AddMinutes(1).ToString("o");
            File.WriteAllText(MarketBook.Stem(folder, "shop") + ".json",
                $$"""{"map":"shop","saved":"{{later}}","shops":[{"id":7,"owner":"o","seen":"{{later}}","items":[]}],"all":[]}""");
            File.SetLastWriteTimeUtc(MarketBook.Stem(folder, "shop") + ".json", DateTime.UtcNow.AddMinutes(1));
            Assert.Equal(1, here.TakeFromDisk(folder));
            Assert.True(here.Has(7));
            here.Save(folder);
            Assert.True(MarketBook.Load(folder, "shop").Has(7));
        }
        finally { Directory.Delete(folder, true); }
    }
}

public class ProfilePoolTests
{
    private static byte[] B(string s) => System.Text.Encoding.UTF8.GetBytes(s);

    [Fact]
    public void A_profile_is_merged_setting_by_setting_and_a_list_is_never_made_a_union()
    {
        var b = B("""{"SkillEverySec":[60,60,0,0,0],"PullMaxMobs":10,"LootPick":[1,2]}""");
        var l = B("""{"SkillEverySec":[60,60,0,0,0],"PullMaxMobs":12,"LootPick":[1,2]}""");
        var r = B("""{"SkillEverySec":[30,60,0,0,0],"PullMaxMobs":10,"LootPick":[1]}""");
        var m = System.Text.Json.Nodes.JsonNode.Parse(PoolMerge.MergeSettings(b, l, r)!)!;
        Assert.Equal("[30,60,0,0,0]", m["SkillEverySec"]!.ToJsonString());
        Assert.Equal(12, (int)m["PullMaxMobs"]!);
        Assert.Equal("[1]", m["LootPick"]!.ToJsonString());
        // Joining (no common base): the pool's.
        var j = System.Text.Json.Nodes.JsonNode.Parse(PoolMerge.MergeSettings(null, l, r)!)!;
        Assert.Equal("[30,60,0,0,0]", j["SkillEverySec"]!.ToJsonString());
        Assert.Equal(PoolKind.Settings, PoolFiles.RuleOf("profiller/Profil1.json")?.Kind);
    }
}
