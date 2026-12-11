using SekoBot.UI;
using SekoBot.Update;
using Xunit;

namespace SekoBot.Tests;

public class TelegramTextTests
{
    [Fact]
    public void Every_menu_command_is_explained_in_the_help()
    {
        foreach (var (command, description) in TelegramText.Menu)
        {
            Assert.Contains("/" + command, TelegramText.Help, StringComparison.Ordinal);
            // Telegram's own limits: lower-case latin letters, 1–32; a description 3–256 characters.
            Assert.Matches("^[a-z0-9_]{1,32}$", command);
            Assert.InRange(description.Length, 3, 256);
        }
    }

    [Theory]
    [InlineData("yardım", "yardim")]
    [InlineData("/Yardım", "yardim")]
    [InlineData("/yardim@PardusBot", "yardim")]
    public void The_help_command_is_understood_however_it_is_written(string text, string command) =>
        Assert.Equal(command, TelegramNotifier.Command(text));

    [Fact]
    public void An_unknown_command_says_what_was_not_understood_then_lists_the_commands()
    {
        string reply = TelegramText.Unknown("naber");
        Assert.StartsWith("❓ \"naber\" bir komut değil.", reply, StringComparison.Ordinal);
        Assert.Contains("/yardim", reply, StringComparison.Ordinal);
        Assert.True(reply.Length < 100); // one line, not the whole list for every "tamam"
        Assert.Contains("…", TelegramText.Unknown(new string('x', 80)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0.62, "▰▰▰▰▰▰▱▱▱▱ %62")]
    [InlineData(1.0, "▰▰▰▰▰▰▰▰▰▰ %100")]
    [InlineData(-0.2, "▱▱▱▱▱▱▱▱▱▱ %0")]
    public void The_hp_bar_shows_ten_steps_and_the_share(double share, string bar) =>
        Assert.Equal(bar, TelegramText.Bar(share));

    [Fact]
    public void A_long_message_is_sent_in_parts_telegram_takes_cut_at_blank_lines()
    {
        string one = new string('a', 3000), two = new string('b', 3000);
        var parts = TelegramNotifier.Parts(one + "\n\n" + two);
        Assert.Equal([one, two], parts);
        Assert.All(TelegramNotifier.Parts(new string('x', 9000)), p => Assert.True(p.Length <= 4000));
        Assert.Equal(["kısa"], TelegramNotifier.Parts("kısa"));
    }
}
