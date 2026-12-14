using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The yang and items the chat tells (lines as Windows' reader gave them from the game's screen).</summary>
public class ChatTallyTests
{
    [Fact]
    public void Yang_and_items_are_counted_players_lines_not()
    {
        var chat = new ChatTally();
        // What the chat showed before: not counted.
        chat.Feed(["9 Yang Kazandın."]);
        var items = chat.Feed(
        [
            "18 Yang Kazandın.",
            "Lv.47 D3Ly: ELMAS EFSN ALTIN EFSN ALINIR PMMMM",
            "15 Yang Kazandın.",
            "XSonSuraX: 100 Yang Kazandın.",
            "Hilal Kılıç+0 Kazandın.",
            "Envanterin dolu. Eşyayı koyacak yer yok.",
            "1.250 Yang Kazandin.",
        ]);
        Assert.Equal(18 + 15 + 1250, chat.Yang);
        Assert.Equal([("Hilal Kılıç+0", 1)], items);
        Assert.Equal(1, chat.ItemCount);
    }

    [Fact]
    public void A_half_read_line_is_not_counted_as_an_item_of_its_own()
    {
        // 2026-12-10: "Barbar Kazandın." read a moment before "Barbar Kılıcı+O Kazandın.": one sword counted twice.
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(SekoBot.Bot.BotEngine).TypeHandle);
        SekoBot.Memory.ItemBook.Learn(new SekoBot.Memory.ItemInfo(920030, "Barbar Kılıcı+0", "ITEM_WEAPON", "WEAPON_SWORD", 4000));
        var chat = new ChatTally();
        chat.Feed([]);
        chat.Feed(["18 Yang Kazandın.", "Barbar Kazandın."]);
        chat.Feed(["18 Yang Kazandın.", "Barbar Kılıcı+O Kazandın."]);
        Assert.Equal(1, chat.ItemCount);
        Assert.Equal(1, chat.Items["Barbar Kılıcı+0"]);
    }

    [Fact]
    public void A_misread_line_of_one_just_counted_is_not_counted_again()
    {
        // 2026-12-11 10:06: "Bambu Kılıcı+0" read next as "Bambu Kıtpct+()": one sword counted twice, the second unknown.
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(SekoBot.Bot.BotEngine).TypeHandle);
        SekoBot.Memory.ItemBook.Learn(new SekoBot.Memory.ItemInfo(920040, "Bambu Kılıcı+0", "ITEM_WEAPON", "WEAPON_SWORD", 160));
        SekoBot.Memory.ItemBook.Learn(new SekoBot.Memory.ItemInfo(920041, "Gümüş Küpe+1", "ITEM_ARMOR", "ARMOR_EAR", 160));
        var chat = new ChatTally();
        chat.Feed([]);
        chat.Feed(["18 Yang Kazandın.", "Bambu Kılıcı+0 Kazandın."]);
        chat.Feed(["18 Yang Kazandın.", "Bambu Kıtpct+() Kazandın.", "Gümüş Küpe+1 Kazandın."]);
        Assert.Equal(2, chat.ItemCount);
        Assert.False(chat.Items.ContainsKey("Bambu Kıtpct+()"));
    }

    [Fact]
    public void A_line_still_shown_is_not_counted_again()
    {
        var chat = new ChatTally();
        chat.Feed([]);
        chat.Feed(["Lv.37 CRUELTR: +9 dolu", "18 Yang Kazandın.", "20 Yang Kazandın."]);
        // Scrolled up one line, one new; the reader read a letter otherwise and missed a line once.
        chat.Feed(["18 Yang Kazandin.", "20 Yang Kazandın.", "18 Yang Kazandın."]);
        Assert.Equal(18 + 20 + 18, chat.Yang);
        chat.Feed(["20 Yang Kazandın.", "18 Yang Kazandın.", "Hilal Kılıç+0 Kazandın."]);
        chat.Feed(["18 Yang Kazandın.", "Hilal Kılıç+0 Kazandın.", "Hilal Kılıç+0 Kazandın."]);
        Assert.Equal(18 + 20 + 18, chat.Yang);
        Assert.Equal(2, chat.Items["Hilal Kılıç+0"]);
    }

    [Fact]
    public void Lines_with_other_numbers_are_other_lines()
    {
        var chat = new ChatTally();
        chat.Feed(["18 Yang Kazandın."]);
        chat.Feed(["19 Yang Kazandın."]);
        Assert.Equal(19, chat.Yang);
    }

    [Theory]
    [InlineData("Mavi İksir (3) Kazandın.", "Mavi İksir", 3)]
    [InlineData("Mavi İksir x2 Kazandın.", "Mavi İksir", 2)]
    [InlineData("5 adet Kırmızı İksir Kazandın.", "Kırmızı İksir", 5)]
    [InlineData("Gök Mavisi Takım+O Kazandın.", "Gök Mavisi Takım+0", 1)]
    [InlineData("Turkuaz Elbise+l Kazandın.", "Turkuaz Elbise+1", 1)]
    public void How_many_of_an_item(string line, string name, int count)
    {
        Assert.Equal((0L, name, count), ChatTally.Parse(line));
    }

    [Theory]
    [InlineData("Bu eşya size ait değil.", true)]
    [InlineData("Bu esya sana ait degil", true)]
    [InlineData("Başkasının eşyasını alamazsın.", true)]
    // The game's own words (2026-12-13), as read.
    [InlineData("Kazanmadığın için bu nesneyi toplayamazsın.", true)]
    [InlineData("Kazanmadğın için bu nesneyi toplayamazsın.", true)]
    [InlineData("Kazanmadığın için bu nesneyi toplayamazş[n.", true)]
    [InlineData("Kazanmadığın için bu nesneyi toplayamazsrn.", true)]
    [InlineData("Kırmızı İksir(B) Kazandın.", false)]
    [InlineData("18 Yang Kazandın.", false)]
    [InlineData("Envanterde yeterli yer yok.", false)]
    public void Someone_elses_item_is_known_by_the_games_words(string line, bool notMine)
    {
        Assert.Equal(notMine, ChatTally.NotMine(line));
    }

    [Theory]
    // The game's words (2026-12-15 01:57), a two-slot axe with single slots free.
    [InlineData("Envanterde yeterli boşluk yok.", true)]
    [InlineData("Envanterde yeterli bosluk yok", true)]
    [InlineData("Envanterde yeterli yer yok.", true)]
    [InlineData("Envanterin dolu. Eşyayı koyacak yer yok.", false)]
    [InlineData("Büyük Balta+0 Kazandın.", false)]
    public void An_item_not_fitting_is_known_by_the_games_words(string line, bool noRoom)
    {
        Assert.Equal(noRoom, ChatTally.NoRoom(line));
    }

    [Fact]
    public void The_games_other_new_lines_are_kept_apart()
    {
        var tally = new ChatTally();
        tally.Feed(["Eski satır"]);
        tally.Feed(["Eski satır", "Bu eşya size ait değil.", "Lv.20 Ali: selam", "18 Yang Kazandın."]);
        Assert.Equal(["Bu eşya size ait değil."], tally.Others);
    }

    [Theory]
    [InlineData("Envanterin dolu. Eşyayı koyacak yer yok.", true)]
    [InlineData("Envanterin dolu. Esyayi koyacak yer yok", true)]
    [InlineData("Düşürülen eşya 1 dakika sonra kaybolacak.", false)]
    public void The_bag_full_line_is_known_by_its_words(string line, bool full)
    {
        Assert.Equal(full, ChatTally.BagFull(line));
    }

    [Fact]
    public void A_line_read_again_with_a_few_letters_otherwise_is_not_a_second_item()
    {
        var chat = new ChatTally();
        chat.Feed([]);
        chat.Feed(["18 Yang Kazandın.", "Zincir Kapşon+0 Kazandın."]);
        // The next read: the same line, "Kapşon" read "Kapşarl" (seen in the game).
        var items = chat.Feed(["18 Yang Kazandın.", "Zincir Kapşarl+0 Kazandın."]);
        Assert.Empty(items);
        Assert.Equal(1, chat.ItemCount);
        // A second one won: a new line under it, counted.
        items = chat.Feed(["Zincir Kapşarl+0 Kazandın.", "Zincir Kapşon+0 Kazandın."]);
        Assert.Single(items);
    }

    [Fact]
    public void A_count_kept_before_a_restart_is_added_back()
    {
        var tally = new ChatTally();
        tally.Restore(1500, new Dictionary<string, int> { ["Azap Yelpazesi+0"] = 3, ["Leylak"] = 1 });
        tally.Restore(500, new Dictionary<string, int> { ["azap yelpazesi+0"] = 2 });
        Assert.Equal(2000, tally.Yang);
        Assert.Equal(6, tally.ItemCount);
        Assert.Equal(5, tally.Items["Azap Yelpazesi+0"]);
    }
    [Fact]
    public void An_item_line_read_again_otherwise_or_after_a_missed_read_is_counted_once()
    {
        var chat = new ChatTally();
        chat.Feed(["9 Yang Kazandın.", "12 Yang Kazandın."]);
        Assert.Single(chat.Feed(["9 Yang Kazandın.", "12 Yang Kazandın.", "Büyük Balta+0 Kazandın."]));
        // Read with letters otherwise (not lined up with the last read): the same line.
        Assert.Empty(chat.Feed(["9 Yang Kazandın.", "12 Yang Kazandın.", "Büyük Baita+0 Kazandin."]));
        // Missed one read, then read again.
        Assert.Empty(chat.Feed(["9 Yang Kazandın.", "12 Yang Kazandın."]));
        Assert.Empty(chat.Feed(["9 Yang Kazandın.", "12 Yang Kazandın.", "Büyük Balta+0 Kazandın."]));
        Assert.Equal(1, chat.Items["Büyük Balta+0"]);
    }

    [Fact]
    public void The_same_item_taken_twice_in_a_row_is_counted_twice()
    {
        var chat = new ChatTally();
        chat.Feed(["9 Yang Kazandın."]);
        chat.Feed(["9 Yang Kazandın.", "Büyük Balta+0 Kazandın."]);
        chat.Feed(["9 Yang Kazandın.", "Büyük Balta+0 Kazandın.", "Büyük Balta+0 Kazandın."]);
        Assert.Equal(2, chat.Items["Büyük Balta+0"]);
        // Later, under another yang line like the first one's: counted (long after).
        for (int k = 0; k < ChatTally.RecountReads + 1; k++)
            chat.Feed([$"{k + 100} Yang Kazandın."]);
        var third = chat.Feed(["9 Yang Kazandın.", "Büyük Balta+0 Kazandın."]);
        Assert.Equal(3, chat.Items["Büyük Balta+0"]);
        // What came in now, not the session's total (the bag map added 3 to the stack: one slot off after).
        Assert.Equal([("Büyük Balta+0", 1)], third);
    }
    [Fact]
    public void A_lone_item_line_read_with_its_plus_0_as_O_later_is_counted_once()
    {
        // Seen 2026-12-09 (15 times a night): the chat's only line, read "+0" a while, then "+O".
        var chat = new ChatTally();
        chat.Feed([]);
        for (int k = 0; k < 6; k++)
            chat.Feed(["Kayısı Ağacı Çan+0 Kazandın."]);
        chat.Feed(["Kayısı Ağacı Çan+O Kazandın."]);
        chat.Feed(["Kayısı Ağacı Çan+0 Kazandın."]);
        Assert.Equal(1, chat.Items["Kayısı Ağacı Çan+0"]);
        Assert.Null(chat.Doubt);
    }
    [Fact]
    public void An_item_line_under_players_lines_read_otherwise_is_counted_once()
    {
        var chat = new ChatTally();
        chat.Feed(["Lv.67 Kuzeyy61: 3000 adt zından parcası satılır", "Lv.72 SmiLeee: golllllllllll"]);
        chat.Feed(["Lv.67 Kuzeyy61: 3000 adt zından parcası satılır", "Lv.72 SmiLeee: golllllllllll", "Büyük Balta+0 Kazandın."]);
        // The line right over it read quite otherwise, the one over that alike; the chat moved on a line.
        var again = chat.Feed(["Lv.67 Kuzeyy61: 3000 adt zından parcası satılır", "Lv.72 SmiLeee: go||I|||||", "Büyük Balta+0 Kazandın.",
            "Lv.43 Canoo66: ÇOK ŞÜKÜR"]);
        Assert.Empty(again);
        Assert.Equal(1, chat.Items["Büyük Balta+0"]);
        Assert.Null(chat.Doubt);
    }
}
