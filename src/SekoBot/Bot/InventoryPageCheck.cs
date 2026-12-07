using SekoBot.Capture;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: an inventory page read only once it is surely shown (the user: "1 den 2 ye geçerken çok hızlı geçiş
/// yapıyor … bazen geç açılabiliyor; birkaç kez bassın"). Its button lit (else clicked again, a few times), and its
/// slots looked at twice a moment apart, alike (drawn fully). Pure logic over the frames.
/// </summary>
internal sealed class InventoryPageCheck
{
    public enum Result { Ready, Wait, Failed }

    /// <summary>Looked at again this soon.</summary>
    public static readonly TimeSpan Again = TimeSpan.FromMilliseconds(400);
    /// <summary>The page's button clicked again at most this often.</summary>
    public const int MostClicks = 5;

    private int _clicks;
    private bool[,]? _last;

    /// <summary>A new page asked for (its button just clicked).</summary>
    public void Reset()
    {
        _clicks = 0;
        _last = null;
    }

    /// <summary>The page shown and settled (Ready), not yet (Wait: its button maybe clicked again, looked at again after
    /// <see cref="Again"/>), or it never showed (Failed).</summary>
    public Result Check(Frame frame, int page, List<BotAction> actions)
    {
        if (ScreenInventory.ShownPage(frame) is int shown && shown != page)
        {
            _last = null;
            if (++_clicks > MostClicks)
            {
                Reset();
                return Result.Failed;
            }
            actions.Add(new ClickAction(ScreenInventory.Tab(frame.Width, frame.Height, page)));
            return Result.Wait;
        }
        if (ScreenInventory.Read(frame) is not { } slots)
        {
            Reset();
            return Result.Ready; // the window gone: the caller sees to it
        }
        if (_last == null || !Same(_last, slots))
        {
            _last = slots;
            return Result.Wait;
        }
        Reset();
        return Result.Ready;
    }

    private static bool Same(bool[,] a, bool[,] b)
    {
        if (a.GetLength(0) != b.GetLength(0) || a.GetLength(1) != b.GetLength(1))
            return false;
        for (int r = 0; r < a.GetLength(0); r++)
            for (int c = 0; c < a.GetLength(1); c++)
                if (a[r, c] != b[r, c])
                    return false;
        return true;
    }
}
