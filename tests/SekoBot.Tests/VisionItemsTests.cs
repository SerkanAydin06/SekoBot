using SekoBot.Vision;
using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

/// <summary>GÖRÜNTÜ mode: an item's name read off the screen judged by the saved item data and the mode's own settings.</summary>
public class VisionItemsTests
{
    static VisionItemsTests()
    {
        ItemBook.Learn(new ItemInfo(910010, "Hilal Kılıç+0", "ITEM_WEAPON", "WEAPON_SWORD", 1000));
        ItemBook.Learn(new ItemInfo(910011, "Hilal Kılıç+3", "ITEM_WEAPON", "WEAPON_SWORD", 90000));
        ItemBook.Learn(new ItemInfo(910012, "Kırmızı İksir(K)", "ITEM_USE", "USE_POTION", 50));
        ItemBook.Learn(new ItemInfo(910013, "Ağıt Plaka Zırh+0", "ITEM_ARMOR", "ARMOR_BODY", 2000));
        ItemBook.Learn(new ItemInfo(910014, "Ruh Taşı", "ITEM_MATERIAL", "MATERIAL_LEATHER", 100));
    }

    private static BotProfile P(string keep = "", string thrown = "") =>
        new() { VisionKeepMinValue = 5000, VisionKeepNames = keep, VisionThrowNames = thrown };

    [Fact]
    public void A_letter_or_two_before_the_name_is_left_out()
    {
        Assert.Equal(910010, VisionItems.Find("C) Hilal kılÇ+0")?.Vnum);
        Assert.Equal(910010, VisionItems.Find("O i Hilal Kılıç+0")?.Vnum);
        Assert.Null(VisionItems.Find("C) Hilal Kılıç+7"));
    }

    [Fact]
    public void The_upgrade_read_as_a_sign_is_zero()
    {
        Assert.Equal("Hilal Kılıç+0", ChatTally.Parse("Hilal Kılıç+(j Kazandın.")?.Item);
        Assert.Equal("Hilal Kılıç+0", ChatTally.Parse("Hilal Kılıç+ü Kazandın.")?.Item);
    }

    [Fact]
    public void A_cheap_weapon_is_thrown_a_dear_one_kept()
    {
        Assert.True(VisionItems.Judge("Hilal Kılıç+0", P()).Throw);
        Assert.False(VisionItems.Judge("Hilal Kılıç+3", P()).Throw);
    }

    [Fact]
    public void A_name_read_a_little_wrong_is_still_found_but_not_with_another_upgrade()
    {
        Assert.Equal(910010, VisionItems.Find("Hilal Kilic+0")?.Vnum);
        Assert.Equal(910013, VisionItems.Find("Agit Plaka Zirh +0")?.Vnum);
        Assert.Null(VisionItems.Find("Hilal Kılıç+7"));
    }

    [Fact]
    public void Potions_materials_and_unknown_items_are_kept()
    {
        Assert.False(VisionItems.Judge("Kırmızı İksir(K)", P()).Throw);
        Assert.False(VisionItems.Judge("Ruh Taşı", P()).Throw);
        Assert.False(VisionItems.Judge("Bambaşka Bir Şey", P()).Throw);
    }

    [Fact]
    public void The_users_lists_come_first_and_the_market_price_counts()
    {
        Assert.False(VisionItems.Judge("Hilal Kılıç+0", P(keep: "hilal")).Throw);
        Assert.True(VisionItems.Judge("Hilal Kılıç+3", P(thrown: "Hilal Kılıç")).Throw);
        Assert.False(VisionItems.Judge("Ağıt Plaka Zırh+0", P(), name => name.StartsWith("Ağıt") ? 20000 : null).Throw);
    }

    [Fact]
    public void The_items_the_bot_picked_are_kept_in_a_file_and_taken_off_when_thrown()
    {
        string path = Path.Combine(Path.GetTempPath(), $"toplanan-{Guid.NewGuid():N}.json");
        try
        {
            var picked = new VisionPicked(path);
            picked.Add("Hilal Kılıç+0");
            picked.Add("Hilal Kilic+0"); // read a little otherwise: the same item
            // PARDUS closed and opened again: still known.
            var again = new VisionPicked(path);
            Assert.Equal(2, again.Count("Hilal Kılıç+0"));
            Assert.Equal(0, again.Count("Ağıt Plaka Zırh+0"));
            again.Thrown("Hilal Kılıç+0");
            Assert.Equal(1, new VisionPicked(path).Count("Hilal Kılıç+0"));
        }
        finally { File.Delete(path); }
    }
}
