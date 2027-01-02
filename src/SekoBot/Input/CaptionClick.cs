using System.Runtime.InteropServices;
using SekoBot.Native;

namespace SekoBot.Input;

/// <summary>
/// The last way to bring the game forward: a click on its title bar. Windows refuses the usual ways while another program
/// takes the keyboard for itself: seen 2027-01-02, VMware (clicked into 15 minutes before) swallowed the Alt tap, the computer's
/// last input stayed at 10:08, and every click the bot needed (the points, a sale, the change of account) was left out.
/// VMware's window covers the screen, so the game is raised first, without being activated.
/// </summary>
internal static class CaptionClick
{
    /// <summary>Not again sooner: two clicks close together would maximize the game.</summary>
    internal static readonly TimeSpan Every = TimeSpan.FromSeconds(3);
    private static readonly nint TopMost = -1, NotTopMost = -2;
    private const uint NoSize = 0x1, NoMove = 0x2;
    private static long _last = -1;
    private static string _toldWhy = "";
    private static long _toldAt;

    /// <summary>Why it wasn't tried, to be told: a new reason, or the same one again after a minute; else null.</summary>
    internal static string? Tell(string why, ref string told, ref long toldAt, long now)
    {
        if (why == told && now - toldAt < 60_000)
            return null;
        (told, toldAt) = (why, now);
        return why;
    }

    private static bool? Left(Action<string> log, string why)
    {
        if (Tell(why, ref _toldWhy, ref _toldAt, Environment.TickCount64) is { } text)
            log($"Oyunun başlık çubuğuna tıklanmadı: {text}.");
        return null;
    }

    /// <summary>Places on the title bar, left of its buttons and right of its icon; none when the window has no title bar.</summary>
    /// <param name="inside">Where the window's inside begins (screen).</param>
    internal static IReadOnlyList<Point> Spots(Rectangle window, Point inside)
    {
        int bar = inside.Y - window.Top;
        if (bar < 16 || window.Width < 300)
            return [];
        return [.. new[] { 0.4, 0.3, 0.5, 0.2 }.Select(f => new Point(window.Left + (int)(window.Width * f), window.Top + bar * 6 / 10))];
    }

    internal static bool Due(long last, long now) => last < 0 || now - last >= Every.TotalMilliseconds;

    /// <returns>Whether the game is in front now; null when it wasn't tried (just tried, no title bar, the mouse held elsewhere).</returns>
    public static bool? Try(nint game, Action<string> log)
    {
        nint front = Win32.GetForegroundWindow();
        var inside = new Win32.POINT();
        if (!Due(_last, Environment.TickCount64) || front == game || Win32.IsIconic(game)
            || !Win32.GetWindowRect(game, out var r) || !Win32.ClientToScreen(game, ref inside))
            return null;
        var spots = Spots(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom), new Point(inside.X, inside.Y));
        if (spots.Count == 0)
            return Left(log, "pencerenin başlık çubuğu yok");
        _last = Environment.TickCount64;
        const uint still = NoSize | NoMove | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER;
        Win32.GetCursorPos(out var cursor);
        bool done = false;
        try
        {
            Win32.SetWindowPos(game, TopMost, 0, 0, 0, 0, still);
            foreach (var spot in spots.Where(s => TouchTap.Shows(game, s)).Take(1))
            {
                Win32.SetCursorPos(spot.X, spot.Y);
                Thread.Sleep(30);
                // Kept elsewhere (the other program holds the mouse too), or something came over it: not clicked.
                if (!Win32.GetCursorPos(out var at) || at.X != spot.X || at.Y != spot.Y || !TouchTap.Shows(game, spot))
                    return Left(log, "fareyi başka bir program (ya da sen) tutuyor");
                Press(Win32.MOUSEEVENTF_LEFTDOWN);
                Thread.Sleep(40);
                Press(Win32.MOUSEEVENTF_LEFTUP);
                for (int i = 0; i < 10 && !(done = Win32.GetForegroundWindow() == game); i++)
                    Thread.Sleep(30);
                return done;
            }
            return Left(log, "başlık çubuğunun üstünde başka pencere var");
        }
        finally
        {
            Win32.SetCursorPos(cursor.X, cursor.Y);
            Win32.SetWindowPos(game, NotTopMost, 0, 0, 0, 0, still);
            if (!done && front != 0)
                Win32.SetWindowPos(game, front, 0, 0, 0, 0, still); // back behind what the user looks at
        }
    }

    private static void Press(uint what)
    {
        var input = new Win32.INPUT { type = Win32.INPUT_MOUSE };
        input.u.mi.dwFlags = what;
        Win32.SendInput(1, [input], Marshal.SizeOf<Win32.INPUT>());
    }
}
