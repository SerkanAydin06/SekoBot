using System.Text.Json.Nodes;
using SekoBot.Config;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The item list changes asked for in chat, put into the settings files once.</summary>
public class ListFixesTests
{
    [Fact]
    public void The_boxes_go_to_the_stay_list_the_dyes_and_arrows_to_the_throw_list_the_rest_kept()
    {
        const string json = """{ "AutoSkills": true, "VisionStayItems": ["Tatlılar"], "VisionSellItems": ["Gümüş Define Sandığı"], "VisionThrowItems": [] }""";
        var root = JsonNode.Parse(ListFixes.Changed(json, ListFixes.All)!)!.AsObject();
        var stay = root["VisionStayItems"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        var sell = root["VisionSellItems"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        var thrown = root["VisionThrowItems"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        Assert.Contains("Tatlılar", stay);
        Assert.Contains("Gümüş Define Sandığı", stay);
        Assert.Contains("Define Sandığı", stay);
        Assert.Contains("YeşimTaşı", stay);
        Assert.Contains("Güç Sandığı", stay);
        Assert.Contains("Zen Fasulye", stay);
        Assert.DoesNotContain("Gümüş Define Sandığı", sell);
        Assert.Contains("Tahta Ok", thrown);
        Assert.Contains("Siyah Saç Boyası", thrown);
        Assert.Contains("Görev Kitabı(Kolay)", thrown);
        Assert.DoesNotContain("Görev Kitabı(Kolay)", stay);
        Assert.True(root["AutoSkills"]!.GetValue<bool>());
        // Done again: nothing doubled.
        var twice = JsonNode.Parse(ListFixes.Changed(root.ToJsonString(), ListFixes.All)!)!.AsObject();
        Assert.Equal(stay.Count, twice["VisionStayItems"]!.AsArray().Count);
        // No item lists (another kind of file): left alone.
        Assert.Null(ListFixes.Changed("""{ "Name": "x" }""", ListFixes.All));
    }

    [Fact]
    public void An_order_left_in_the_folder_is_done_once_and_only_in_the_files_named()
    {
        string folder = Directory.CreateTempSubdirectory("emir").FullName;
        try
        {
            const string before = """{ "LootPick": [1, 2, 3], "LootBonuses": [], "Name": "Çelik" }""";
            string one = Path.Combine(folder, "profile.json"), other = Path.Combine(folder, "other.json"), order = Path.Combine(folder, ListFixes.OrderFile);
            File.WriteAllText(one, before);
            File.WriteAllText(other, before);
            File.WriteAllText(order, """
                { "Files": ["profile.json", "missing.json"], "Remove": { "LootPick": [2, 9] },
                  "Set": { "LootBonuses": [{ "Type": 2, "Min": 30, "Items": "" }] } }
                """);
            ListFixes.ApplyOrder(folder);
            var root = JsonNode.Parse(File.ReadAllText(one))!.AsObject();
            Assert.Equal([1, 3], root["LootPick"]!.AsArray().Select(n => n!.GetValue<int>()));
            Assert.Equal(30, root["LootBonuses"]![0]!["Min"]!.GetValue<int>());
            Assert.Equal("Çelik", root["Name"]!.GetValue<string>());
            Assert.Equal(before, File.ReadAllText(other));
            Assert.False(File.Exists(order));
            File.WriteAllText(one, before); // changed by the user later: not done again
            ListFixes.ApplyOrder(folder);
            Assert.Equal(before, File.ReadAllText(one));
        }
        finally { Directory.Delete(folder, true); }
    }
}
