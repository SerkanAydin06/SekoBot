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
}
