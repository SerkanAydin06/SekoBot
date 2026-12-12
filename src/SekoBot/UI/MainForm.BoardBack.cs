using SekoBot.Input;

namespace SekoBot.UI;

/// <summary>
/// The USB board failed while the bot ran (2026-12-12 11:52: it answered no more, found in its program-loading mode):
/// the bot stopped, and started again by itself once the board answers (the user: "kart hata verirse bot kapanıp
/// açılsın"). A board left in its loading mode (its RPI-RP2 drive showing) is given its program again. Meanwhile
/// nothing is pressed or clicked any other way: with the board chosen every key and click goes only through it.
/// </summary>
internal sealed partial class MainForm
{
    private DateTime _boardLostAt = DateTime.MinValue, _boardTriedAt = DateTime.MinValue, _boardFlashedAt = DateTime.MinValue;
    /// <summary>The board looked for again this often.</summary>
    internal static readonly TimeSpan BoardTryEvery = TimeSpan.FromSeconds(5);
    /// <summary>A board in its loading mode given its program again at most this often.</summary>
    internal static readonly TimeSpan BoardFlashAgain = TimeSpan.FromMinutes(2);

    /// <summary>Started again by itself after an input failure: only with the board chosen and the farm running.</summary>
    internal static bool RestartsAfterBoard(InputWay way, bool farming) => way == InputWay.Board && farming;

    /// <summary>The input stopped working: the bot stopped; with the board, waited for and started again.</summary>
    private void InputFailed(string error)
    {
        bool again = RestartsAfterBoard(InputDriver.Way, _engine is { BotRunning: true });
        StopBot("girdi durdu: " + error);
        if (!again || _engine is not { } e)
            return;
        _boardLostAt = DateTime.Now;
        _boardTriedAt = DateTime.MinValue;
        const string text = "🔌 USB kart cevap vermiyor; bot durdu. Kart yeniden bulununca kendiliğinden kaldığı yerden devam edecek " +
                            "(kart yokken hiçbir tuşa basılmaz, hiçbir yere tıklanmaz).";
        WriteLog(text);
        e.Notify(text);
    }

    /// <summary>Waiting for the board: looked for every few seconds, given its program when it waits for one, the farm
    /// started again once it answers.</summary>
    private void BoardBackTick()
    {
        if (_boardLostAt == DateTime.MinValue || _engine is not { } e)
            return;
        if (e.BotRunning || InputDriver.Way != InputWay.Board)
        {
            _boardLostAt = DateTime.MinValue; // started by the user meanwhile, or the board no more chosen
            return;
        }
        var now = DateTime.Now;
        if (now - _boardTriedAt < BoardTryEvery)
            return;
        _boardTriedAt = now;
        if (BoardFlasher.BootDrives().Count == 1 && now - _boardFlashedAt >= BoardFlashAgain)
        {
            _boardFlashedAt = now;
            WriteLog("🔌 USB kart programlama kipinde kalmış; programı yeniden yükleniyor: " + BoardFlasher.Flash());
            return;
        }
        try
        {
            _ = UsbBoard.Shared;
        }
        catch (InvalidOperationException)
        {
            return;
        }
        _boardLostAt = DateTime.MinValue;
        StartWork(e, FarmMode, "USB kart yeniden bulundu");
    }
}
