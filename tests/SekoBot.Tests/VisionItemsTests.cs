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
        ItemBook.Learn(new ItemInfo(910015, "Kış Etkinlik Kutusu", "ITEM_GIFTBOX", "", 10));
        ItemBook.Learn(new ItemInfo(910016, "Siyah Kaplan Yelpazesi+0", "ITEM_WEAPON", "WEAPON_FAN", 600));
        ItemBook.Learn(new ItemInfo(910017, "Yılan yelpazesi+0", "ITEM_WEAPON", "WEAPON_FAN", 360000));
        ItemBook.Learn(new ItemInfo(910018, "Kaplanca", "ITEM_COSTUME", "", 0));
        ItemBook.Learn(new ItemInfo(910019, "Kaplanca Plaka Zırh+0", "ITEM_ARMOR", "ARMOR_BODY", 8000));
        ItemBook.Learn(new ItemInfo(910020, "Bambino", "ITEM_PET", "", 0));
        ItemBook.Learn(new ItemInfo(910031, "Beyaz Aslan", "ITEM_COSTUME", "COSTUME_MOUNT", 0));
    }

    private static BotProfile P(string keep = "", string thrown = "") =>
        new() { VisionKeepMinValue = 5000, VisionKeepNames = keep, VisionThrowNames = thrown };

    [Fact]
    public void A_potion_or_an_item_to_keep_known_in_the_bots_slot_is_the_users_not_to_sell()
    {
        // 2026-12-11: a "Tut" armour and two potions known in the bot's slots stayed the bot's, shown "satılacak".
        var p = P();
        p.VisionStayItems = ["Ağıt Plaka Zırh"];
        Assert.True(VisionItems.BagVerdict("Kırmızı İksir(K)", p)?.Stay);
        // Named by its picture without its size (2026-12-12).
        Assert.True(VisionItems.BagVerdict("Kırmızı İksir", p)?.Stay);
        // A purple one (a stat raised a while) is a potion too.
        ItemBook.Learn(new ItemInfo(910032, "Mor İksir (K)", "ITEM_USE", "USE_ABILITY_UP", 0));
        Assert.True(VisionItems.BagVerdict("Mor İksir (K)", p)?.Stay);
        // A name known by its picture (no "+N") isn't taken for a like one ("Kaplanca Plaka Zırh+0" for "Ağıt Plaka Zırh").
        p.VisionStayItems = ["Ağıt Plaka Zırh", "Kırmızı İksir(K)"];
        ItemBook.Learn(new ItemInfo(910033, "Ağır Plaka Zırh", "ITEM_ARMOR", "ARMOR_BODY", 100));
        Assert.True(VisionItems.BagVerdict("Ağıt Plaka Zırh", p)?.Stay);
        Assert.True(VisionItems.BagVerdict("Ağıt Plaka Zırh", p)?.Stay);
        Assert.False(VisionItems.BagVerdict("Hilal Kılıç+0", p)?.Stay);
        var empty = new bool[8, 6];
        for (int i = 0; i < 48; i++)
            empty[i / 6, i % 6] = i >= 3;
        var map = new VisionBagMap { BotSlots = [0, 1, 2], BotNames = new() { [0] = "Kırmızı İksir(K)", [1] = "Ağıt Plaka Zırh", [2] = "Hilal Kılıç+0" } };
        map.Seen(0, empty);
        map.Rejudge(n => VisionItems.BagVerdict(n, p));
        Assert.Equal([2], map.BotSlots.Select(s => s % 1000));
    }

    [Fact]
    public void Back_from_the_seller_no_group_is_gathered_till_the_hp_is_full()
    {
        // The user (2026-12-12): 06:47 back from the seller into 24 mobs, gathered at once, died.
        Assert.True(VisionBrain.WaitsAfterTrip(true, 0.7, TimeSpan.FromSeconds(5)));
        Assert.False(VisionBrain.WaitsAfterTrip(true, 0.96, TimeSpan.FromSeconds(5)));
        Assert.False(VisionBrain.WaitsAfterTrip(false, 0.5, TimeSpan.FromSeconds(5)));
        Assert.False(VisionBrain.WaitsAfterTrip(true, 0.7, TimeSpan.FromSeconds(41))); // not for ever
    }

    [Fact]
    public void The_panel_shows_the_exp_the_meter_took_not_a_misread_look()
    {
        // 2026-12-12 12:54: the bar at %0,01 while 776.009 EXP were left (a misread look shown).
        var misread = new CharacterSheet("Nargitay", 23, 116, 776009);
        var counted = new CharacterSheet("Nargitay", 23, 1759331, 776009);
        Assert.Equal(1759331, BotEngine.Trusted(misread, counted)!.Exp);
        Assert.Equal(116, BotEngine.Trusted(misread, counted with { Level = 22 })!.Exp); // another level: as read
        Assert.Null(BotEngine.Trusted(null, counted));
    }

    [Fact]
    public void No_walk_to_the_seller_for_three_slots_or_fewer()
    {
        // The user (2026-12-12): 11:19 a 4.5 minute trip sold two items.
        Assert.False(BotEngine.WorthTrip(2));
        Assert.False(BotEngine.WorthTrip(3));
        Assert.True(BotEngine.WorthTrip(4));
    }

    [Fact]
    public void A_bag_with_room_and_nothing_of_the_bots_is_not_emptied_again_for_the_chats_warning()
    {
        // 2026-12-12 11:27 / 11:29: "bag full" in the chat (a spear needing two slots), 8 free, nothing to throw: walked out twice.
        Assert.True(BotEngine.NothingToEmpty(free: 8, cleanAt: 5, thrown: 0, sellInstead: false, toSell: 0));
        Assert.False(BotEngine.NothingToEmpty(free: 8, cleanAt: 5, thrown: 2, sellInstead: false, toSell: 0));
        Assert.False(BotEngine.NothingToEmpty(free: 3, cleanAt: 5, thrown: 0, sellInstead: false, toSell: 0));
        Assert.False(BotEngine.NothingToEmpty(free: 8, cleanAt: 5, thrown: 0, sellInstead: false, toSell: 4));
    }

    [Fact]
    public void An_empty_potion_slot_is_filled_at_the_seller_before_the_way_back()
    {
        // 2026-12-12 11:09: the potions ran out before the trip; the slots were filled only back among the mobs.
        Assert.True(BotEngine.SlotRefillHeld(BotEngine.SellTrip.Selling));
        Assert.False(BotEngine.SlotRefillHeld(BotEngine.SellTrip.Ready));
    }

    [Fact]
    public void A_rare_picture_is_kept_apart_from_the_ones_taken_each_minute()
    {
        Assert.True(BotEngine.RoutineShot("karakter-penceresi-exp"));
        Assert.True(BotEngine.RoutineShot("envanter-2"));
        Assert.False(BotEngine.RoutineShot("satici-bulunamadi"));
    }

    [Fact]
    public void Out_of_the_area_for_the_bag_it_stays_out_while_looking_and_after_a_hit()
    {
        // 2026-12-12 03:23 / 03:39: hit while looking at the bag out there, walked back into the area, out again later.
        Assert.True(BotEngine.KeepOutside(goOutside: true, outside: true, bagActive: true, retrySoon: false));
        Assert.True(BotEngine.KeepOutside(goOutside: true, outside: true, bagActive: false, retrySoon: true));
        Assert.False(BotEngine.KeepOutside(goOutside: true, outside: true, bagActive: false, retrySoon: false));
        Assert.False(BotEngine.KeepOutside(goOutside: true, outside: false, bagActive: true, retrySoon: true));
        // Only once: hit again, the fight comes first (04:43–04:45 looked again every 5 s for two minutes).
        Assert.True(BotEngine.RetryOutside(retriedAlready: false, outside: true));
        Assert.False(BotEngine.RetryOutside(retriedAlready: true, outside: true));
    }

    [Fact]
    public void A_page_read_far_fuller_than_last_time_is_doubted_once()
    {
        // 2026-12-11 22:55: "0 boş yer (0 + 0)" after 11 + 43: every empty slot taken for the bot's.
        Assert.True(BotEngine.BagReadDoubted(0, 43, false));
        Assert.False(BotEngine.BagReadDoubted(0, 43, true));
        Assert.False(BotEngine.BagReadDoubted(38, 43, false));
        Assert.False(BotEngine.BagReadDoubted(0, -1, false));
    }

    [Fact]
    public void A_mount_read_on_the_ground_is_another_label_read_wrong()
    {
        // 2026-12-11 21:50: "Beyaz Aslan" (a mount) walked to and Z pressed: a pelt to be thrown came in.
        Assert.Null(BotEngine.GroundItem("Beyaz Aslan"));
    }

    [Fact]
    public void A_letter_or_two_before_the_name_is_left_out()
    {
        Assert.Equal(910010, VisionItems.Find("C) Hilal kılÇ+0")?.Vnum);
        Assert.Equal(910010, VisionItems.Find("O i Hilal Kılıç+0")?.Vnum);
        Assert.Null(VisionItems.Find("C) Hilal Kılıç+7"));
    }

    [Fact]
    public void A_name_with_its_start_cut_off_is_not_taken_for_a_like_dear_one()
    {
        // "Siyah Kap" hidden behind another label: not the 72.000 yang "Yılan yelpazesi+0".
        Assert.Null(VisionItems.Find("lan Yelpazesi+0"));
        Assert.Equal(910017, VisionItems.Find("Yılan Yelpazesi+0")?.Vnum);
        Assert.Equal(910016, VisionItems.Find("Siyah Kaplan Yelpazesi+0")?.Vnum);
    }

    [Fact]
    public void A_pets_name_that_starts_a_longer_items_name_is_not_taken_from_the_ground()
    {
        Assert.Null(BotEngine.GroundItem("Kaplanca"));
        Assert.Equal("Kaplanca Plaka Zırh+0", BotEngine.GroundItem("Kaplanca Plaka Zırh+0")?.Name);
        // A pet with no longer name like it: read as it is.
        Assert.Equal("Bambino", BotEngine.GroundItem("Bambino")?.Name);
    }

    [Fact]
    public void A_name_much_shorter_than_its_label_is_part_of_two_labels()
    {
        Assert.True(BotEngine.PartOfWider("Hilal", 118, 1000));
        Assert.False(BotEngine.PartOfWider("Hilal kılıç+0", 118, 1000));
        Assert.False(BotEngine.PartOfWider("Kurt Postu", 60, 1000));
        // A name that is the start of a longer one: a closer look (its box as wide as the longer one's).
        Assert.True(BotEngine.PartOfWider("YeşimTaşı", 89, 1000, 1.0)); // "Kurt Postu" is 60 px: ~4.8 px a letter + 12
        Assert.False(BotEngine.PartOfWider("YeşimTaşı", 58, 1000, 1.0));
        Assert.False(BotEngine.PartOfWider("Yang", 33, 1000));
        Assert.False(BotEngine.PartOfWider("Siyah Kaplan Yelpazesi+0", 143, 1000));
    }

    [Fact]
    public void The_upgrade_read_as_a_sign_is_zero()
    {
        Assert.Equal("Hilal Kılıç+0", ChatTally.Parse("Hilal Kılıç+(j Kazandın.")?.Item);
        // The yang line misread: yang, not an item.
        Assert.Equal((27L, (string?)null, 0), ChatTally.Parse("27 Yana Kazandın."));
        Assert.Equal((50L, (string?)null, 0), ChatTally.Parse("50 'Yang Kazandın."));
        Assert.Equal((22L, (string?)null, 0), ChatTally.Parse("22 Y eır-ıg Kazandın."));
        Assert.Equal((27L, (string?)null, 0), ChatTally.Parse("27 Kazandın."));
        Assert.Equal((0L, (string?)null, 0), ChatTally.Parse("Ana Kazandın."));
        Assert.Equal((18L, (string?)null, 0), ChatTally.Parse("18 Yang Kazandın."));
        Assert.Equal("Anahtar", ChatTally.Parse("Anahtar Kazandın.")?.Item);
        // "Kazandın" with its ı misread (2026-12-11: 19 lines lost, the yang never counted).
        Assert.Equal((38L, (string?)null, 0), ChatTally.Parse("38 Yang Kazandrn."));
        Assert.Equal((27L, (string?)null, 0), ChatTally.Parse("27 Yang Kazandtn."));
        Assert.Equal((26L, (string?)null, 0), ChatTally.Parse("26 Yang Kazand[n."));
        Assert.Equal((2250L, (string?)null, 0), ChatTally.Parse("2.250 Yang Kazandrn."));
        Assert.Equal((75L, (string?)null, 0), ChatTally.Parse("75 Yang Kazandşn."));
        Assert.Equal((29L, (string?)null, 0), ChatTally.Parse("29 Yang Kazanden."));
        Assert.Null(ChatTally.Parse("Kırmızı Kazandırı."));
        // "Yang" read "Yarıg" (2026-12-11 12:23: counted as an item, a bag slot).
        Assert.Equal((0L, (string?)null, 0), ChatTally.Parse("Yarıg Kazandın."));
        Assert.Equal((0L, (string?)null, 0), ChatTally.Parse("-.2 Yarıg Kazandın."));
        Assert.Equal((42L, (string?)null, 0), ChatTally.Parse("42 Yarıg Kazandın."));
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
    public void Other_items_are_sold_left_in_the_bag_or_thrown_as_set_potions_never_thrown()
    {
        var sell = new BotProfile { VisionOtherItems = VisionItems.OtherItemsSell };
        var stay = new BotProfile { VisionOtherItems = VisionItems.OtherItemsStay };
        var thrown = new BotProfile { VisionOtherItems = VisionItems.OtherItemsThrow };
        Assert.False(VisionItems.Judge("Kış Etkinlik Kutusu", sell) is { Throw: true } or { Stay: true });
        Assert.True(VisionItems.Judge("Kış Etkinlik Kutusu", stay).Stay);
        Assert.False(VisionItems.Judge("Kış Etkinlik Kutusu", stay).Throw);
        Assert.True(VisionItems.Judge("Kış Etkinlik Kutusu", thrown).Throw);
        Assert.False(VisionItems.Judge("Kırmızı İksir(K)", thrown) is { Throw: true } or { Stay: true });
        // Weapons go by their worth whatever the setting.
        Assert.True(VisionItems.Judge("Hilal Kılıç+0", stay).Throw);
    }

    [Fact]
    public void Event_items_are_always_picked_kept_and_important()
    {
        // The user (2026-12-09): the event items the memory mode learnt are to be picked for sure, never sold or thrown.
        ItemBook.Learn(new ItemInfo(910021, "Deneme Etkinlik Kartı", "ITEM_USE", "", 10));
        var before = Loot.AllEventItems;
        Loot.AllEventItems = [.. before, 910021];
        try
        {
            var thrown = new BotProfile { VisionOtherItems = VisionItems.OtherItemsThrow, VisionImportantValue = 20000 };
            var verdict = VisionItems.Judge("Deneme Etkinlik Kartı", thrown);
            Assert.True(verdict.Stay);
            Assert.False(verdict.Throw);
            Assert.Equal("etkinlik eşyası", VisionItems.Important("Deneme Etkinlik Kartı", thrown));
            // Not an event item: as the setting says.
            Assert.True(VisionItems.Judge("Kış Etkinlik Kutusu", thrown).Throw);
        }
        finally
        {
            Loot.AllEventItems = before;
        }
    }

    [Fact]
    public void A_ground_item_with_its_upgrade_unread_is_judged_as_mobs_drop_it()
    {
        // 2026-12-11 04:00: a 100 yang shoe ("+?") taken since a +9 one would sell.
        ItemBook.Learn(new ItemInfo(910090, "Deneme Pabuç+0", "ITEM_ARMOR", "ARMOR_FOOTS", 100));
        ItemBook.Learn(new ItemInfo(910091, "Deneme Pabuç+4", "ITEM_ARMOR", "ARMOR_FOOTS", 400));
        ItemBook.Learn(new ItemInfo(910092, "Deneme Pabuç+9", "ITEM_ARMOR", "ARMOR_FOOTS", 50000));
        var p = new BotProfile { VisionKeepMinValue = 2000 };
        Assert.Null(VisionItems.JudgeBase("Deneme Pabuç", p));
        Assert.True(VisionItems.JudgeBase("Deneme Pabuç", p, upTo: BotEngine.GroundUpgradeMost)?.Throw);
    }

    [Fact]
    public void The_stay_list_comes_before_everything()
    {
        var p = new BotProfile { VisionKeepMinValue = 5000, VisionStayNames = "etkinlik, hilal", VisionThrowNames = "Hilal", VisionOtherItems = VisionItems.OtherItemsThrow };
        Assert.True(VisionItems.Judge("Kış Etkinlik Kutusu", p).Stay);
        Assert.True(VisionItems.Judge("Hilal Kılıç+0", p).Stay);
        Assert.False(VisionItems.Judge("Hilal Kılıç+0", p).Throw);
        Assert.True(VisionItems.JudgeBase("Hilal Kılıç", p)?.Stay);
    }

    [Fact]
    public void Items_picked_in_the_list_go_by_the_item_itself_every_upgrade_not_a_part_of_the_name()
    {
        var p = new BotProfile { VisionKeepMinValue = 5000, VisionStayItems = ["Kış Etkinlik Kutusu"], VisionSellItems = ["Hilal Kılıç"], VisionThrowItems = ["Ruh Taşı"] };
        Assert.True(VisionItems.Judge("Kış Etkinlik Kutusu", p).Stay);
        Assert.False(VisionItems.Judge("Hilal Kılıç+0", p) is { Throw: true } or { Stay: true });
        Assert.True(VisionItems.Judge("Ruh Taşı", p).Throw);
        // Only the item itself: "Kılıç" picked is not "Hilal Kılıç".
        var part = new BotProfile { VisionKeepMinValue = 5000, VisionSellItems = ["Kılıç"] };
        Assert.True(VisionItems.Judge("Hilal Kılıç+0", part).Throw);
    }

    [Fact]
    public void A_slot_left_in_the_bag_is_no_longer_the_bots()
    {
        var map = new VisionBagMap();
        map.Seen(0, new bool[8, 6] { { true, true, true, true, true, true }, { true, true, true, true, true, true }, { true, true, true, true, true, true }, { true, true, true, true, true, true }, { true, true, true, true, true, true }, { true, true, true, true, true, true }, { true, true, true, true, true, true }, { true, true, true, true, true, true } });
        Assert.True(map.Picked("Kış Etkinlik Kutusu", VisionItems.Find("Kış Etkinlik Kutusu")) > 0);
        int slot = map.LastSlot;
        Assert.True(map.IsBot(0, slot / 6, slot % 6));
        map.Release(slot, false);
        Assert.False(map.IsBot(0, slot / 6, slot % 6));
    }

    [Fact]
    public void A_kept_item_ticked_after_it_was_picked_is_no_longer_the_bots()
    {
        var map = new VisionBagMap();
        map.Seen(0, new bool[8, 6] { { true, true, true, true, true, true }, { true, true, true, true, true, true }, { true, true, true, true, true, true }, { true, true, true, true, true, true }, { true, true, true, true, true, true }, { true, true, true, true, true, true }, { true, true, true, true, true, true }, { true, true, true, true, true, true } });
        Assert.True(map.Picked("Kış Etkinlik Kutusu", VisionItems.Find("Kış Etkinlik Kutusu")) > 0);
        int box = map.LastSlot;
        Assert.True(map.Picked("Hilal Kılıç+0", VisionItems.Find("Hilal Kılıç+0")) > 0);
        int sword = map.LastSlot;
        // Picked to be sold; then "Tut" ticked for the box, "At" for the sword.
        var p = new BotProfile { VisionStayItems = ["Kış Etkinlik Kutusu"], VisionThrowItems = ["Hilal Kılıç"] };
        Assert.Equal(1, map.Rejudge(name => VisionItems.Judge(name, p)));
        Assert.False(map.IsBot(0, box / 6, box % 6));
        Assert.True(map.IsBot(0, sword / 6, sword % 6));
        Assert.True(map.IsJunk(0, sword / 6, sword % 6));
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
