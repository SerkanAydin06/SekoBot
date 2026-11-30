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
}
