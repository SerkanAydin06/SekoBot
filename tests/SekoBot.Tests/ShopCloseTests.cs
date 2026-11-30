using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

/// <summary>A shop window slow to close (or a memory read that failed once) no longer ends the market watch.</summary>
public class ShopCloseTests
{
    private const int Shop = 77;

    private static Task<bool> Run(Func<int, (bool, int?)> readAt, Action? pressed = null, int rounds = BotEngine.ShopCloseRounds)
    {
        int reads = 0;
        return BotEngine.CloseShopUntilGone(() => readAt(reads++), Shop, () => { pressed?.Invoke(); return Task.CompletedTask; },
            _ => Task.CompletedTask, rounds: rounds);
    }

    [Fact]
    public async Task A_read_that_failed_once_is_not_taken_as_still_open()
    {
        // 2026-11-30: "Pazar taraması hatası: … dükkanı kapanmadı" — one unreadable moment ended the watch.
        Assert.True(await Run(n => n == 0 ? (false, null) : (true, null)));
    }

    [Fact]
    public async Task A_window_closing_only_after_several_presses_is_waited_for()
    {
        int presses = 0;
        Assert.True(await Run(_ => presses >= 6 ? (true, null) : (true, Shop), () => presses++));
        Assert.Equal(6, presses);
    }

    [Fact]
    public async Task Nothing_is_pressed_while_the_window_cannot_be_read()
    {
        int presses = 0;
        Assert.False(await Run(_ => (false, null), () => presses++, rounds: 5));
        Assert.Equal(0, presses);
    }

    [Fact]
    public async Task A_window_that_stays_open_gives_up_after_the_rounds()
    {
        int presses = 0;
        Assert.False(await Run(_ => (true, Shop), () => presses++, rounds: 5));
        Assert.Equal(5, presses);
    }

    [Fact]
    public async Task With_a_slow_game_the_next_press_waits_its_time()
    {
        // The shop closes 2 s after the first Esc: no second Esc (it opened the game's menu).
        int presses = 0, waitedMs = 0;
        bool closed = await BotEngine.CloseShopUntilGone(() => waitedMs >= 2000 ? (true, null) : (true, Shop), Shop,
            () => { presses++; return Task.CompletedTask; }, ms => { waitedMs += ms; return Task.CompletedTask; });
        Assert.True(closed);
        Assert.Equal(1, presses);
    }

    private static async Task<(string? Stuck, int Presses, List<string> Told)> Clear(Func<int, (bool, string?)> readAt, int closesAfter = int.MaxValue, int rounds = 4)
    {
        int reads = 0, presses = 0;
        var told = new List<string>();
        string? stuck = await BotEngine.ClearWindowsUntilGone(() => presses >= closesAfter ? (true, null) : readAt(reads++),
            () => { presses++; return Task.CompletedTask; }, _ => Task.CompletedTask, told.Add, rounds);
        return (stuck, presses, told);
    }

    [Fact]
    public async Task The_games_Esc_menu_is_closed_before_the_next_stall()
    {
        var (stuck, presses, told) = await Clear(_ => (true, "EscMenu"), closesAfter: 1);
        Assert.Null(stuck);
        Assert.Equal(1, presses);
        Assert.Equal(["EscMenu"], told);
        Assert.Equal("Esc menüsü", BotEngine.WindowName("EscMenu"));
    }

    [Fact]
    public async Task A_window_that_stays_open_is_named_and_the_message_window_is_not_pressed_on()
    {
        var (stuck, presses, _) = await Clear(_ => (true, "inventory"));
        Assert.Equal("inventory", stuck);
        Assert.Equal(4, presses);
        var (typing, typed, _) = await Clear(_ => (true, SekoBot.Memory.GameWorldReader.MessageWindow));
        Assert.NotNull(typing);
        Assert.Equal(0, typed);
    }

    [Fact]
    public async Task Nothing_open_is_nothing_to_do()
    {
        var (stuck, presses, _) = await Clear(_ => (true, null));
        Assert.Null(stuck);
        Assert.Equal(0, presses);
    }
}
