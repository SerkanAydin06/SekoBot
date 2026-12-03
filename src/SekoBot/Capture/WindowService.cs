using System.Text;
using SekoBot.Native;

namespace SekoBot.Capture;

/// <summary>Immutable identity of a top-level window.</summary>
internal sealed record WindowInfo(nint Handle, uint ProcessId, string Title,
    int Width, int Height, bool IsMinimized)
{
    /// <summary>The game window ("Mobile2 Global", or any Metin2 client) — not its launcher, which has the same title
    /// (seen: the launcher arranged among the games as one of them), nor a folder or a browser tab named after it.</summary>
    public bool IsMetin2 => WindowService.IsGameTitle(Title) && !WindowService.IsLauncher(ProcessId);

    public override string ToString() => $"{Title} · {Width}×{Height} · PID {ProcessId}";
}

internal static class WindowService
{
    /// <summary>Window titles that count as the game; the first one comes from the profile.</summary>
    public static string[] GameTitles { get; set; } = ["Mobile2 Global", "Metin2"];

    private static string Squash(string text) => text.Replace(" ", "", StringComparison.Ordinal);

    /// <summary>The game's window; not its launcher ("Metin2f Patcher v0.1" was taken for the game once).</summary>
    public static bool IsGameTitle(string title) =>
        !title.Contains("Patcher", StringComparison.OrdinalIgnoreCase) &&
        GameTitles.Any(t => t.Length > 0 && Squash(title).Contains(Squash(t), StringComparison.OrdinalIgnoreCase));

    private static readonly Dictionary<uint, bool> _launchers = [];

    /// <summary>
    /// Programs whose windows are never the game, whatever their title: a folder open in Explorer
    /// ("C:\…\Mobile2Global - Dosya Gezgini" was taken for a game on 2026-12-03: PARDUS 1 attached to it and couldn't
    /// read its memory, and the small mode went to the bar for "2 games"), browsers, editors, chat programs.
    /// </summary>
    internal static readonly HashSet<string> NotGamePrograms = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "chrome", "msedge", "firefox", "opera", "opera_gx", "brave", "vivaldi", "iexplore",
        "notepad", "notepad++", "code", "discord", "telegram", "whatsapp", "skype", "ms-teams", "teams",
    };

    /// <summary>Whether the process is not the game: its launcher (Mobile2Launcher, a patcher), or a program of
    /// <see cref="NotGamePrograms"/>.</summary>
    public static bool IsLauncher(uint processId)
    {
        lock (_launchers)
        {
            if (_launchers.TryGetValue(processId, out bool known))
                return known;
            bool launcher;
            try
            {
                using var process = System.Diagnostics.Process.GetProcessById((int)processId);
                launcher = process.ProcessName.Contains("Launcher", StringComparison.OrdinalIgnoreCase)
                           || process.ProcessName.Contains("Patcher", StringComparison.OrdinalIgnoreCase)
                           || NotGamePrograms.Contains(process.ProcessName);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { launcher = false; }
            if (_launchers.Count > 500)
                _launchers.Clear();
            _launchers[processId] = launcher;
            return launcher;
        }
    }

    public static IReadOnlyList<WindowInfo> GetOpenWindows()
    {
        var found = new List<WindowInfo>();
        uint self = (uint)Environment.ProcessId;
        Win32.EnumWindows((hwnd, _) =>
        {
            if (!Win32.IsWindowVisible(hwnd))
                return true;
            int length = Win32.GetWindowTextLength(hwnd);
            if (length < 2)
                return true;
            var text = new StringBuilder(length + 1);
            Win32.GetWindowText(hwnd, text, text.Capacity);
            string title = text.ToString().Trim();
            if (title.Length == 0 || !Win32.GetClientRect(hwnd, out var client))
                return true;
            int width = client.Right - client.Left;
            int height = client.Bottom - client.Top;
            bool minimized = Win32.IsIconic(hwnd);
            if (!minimized && (width < 160 || height < 100))
                return true;
            Win32.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == self)
                return true;
            found.Add(new WindowInfo(hwnd, pid, title, width, height, minimized));
            return true;
        }, 0);

        return found
            .OrderByDescending(w => w.IsMetin2)
            .ThenBy(w => w.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    /// <summary>Checks that the HWND still belongs to the same process.</summary>
    public static bool IsAlive(WindowInfo target, out string error)
    {
        error = "";
        if (!Win32.IsWindow(target.Handle))
        {
            error = "Seçilen pencere kapandı. Yeniden tarayın.";
            return false;
        }
        Win32.GetWindowThreadProcessId(target.Handle, out uint pid);
        if (pid != target.ProcessId)
        {
            error = "Pencere kimliği değişti. Yeniden bağlanın.";
            return false;
        }
        return true;
    }

    /// <summary>Client area in screen pixels.</summary>
    public static bool TryGetClientScreenRect(WindowInfo target, out Rectangle rect, out string error)
    {
        rect = Rectangle.Empty;
        if (!IsAlive(target, out error))
            return false;
        if (Win32.IsIconic(target.Handle))
        {
            error = "Oyun penceresi simge durumunda. Önce geri yükleyin.";
            return false;
        }
        if (!Win32.GetClientRect(target.Handle, out var client))
        {
            error = "Oyun penceresinin görüntü alanı okunamadı.";
            return false;
        }
        int width = client.Right - client.Left;
        int height = client.Bottom - client.Top;
        if (width < 32 || height < 32 || width > 7680 || height > 4320)
        {
            error = "Oyun penceresinin görüntü alanı geçersiz.";
            return false;
        }
        var origin = new Win32.POINT();
        if (!Win32.ClientToScreen(target.Handle, ref origin))
        {
            error = "Oyun penceresinin ekran konumu okunamadı.";
            return false;
        }
        rect = new Rectangle(origin.X, origin.Y, width, height);
        return true;
    }

    /// <summary>
    /// Windows Graphics Capture returns the whole visible window frame
    /// (DWM extended frame bounds). This returns where the client area sits inside it.
    /// </summary>
    public static bool TryGetClientRectInCapture(WindowInfo target, out Rectangle rect)
    {
        rect = Rectangle.Empty;
        if (!TryGetClientScreenRect(target, out var client, out _))
            return false;
        Win32.RECT frame;
        int size = System.Runtime.InteropServices.Marshal.SizeOf<Win32.RECT>();
        if (Win32.DwmGetWindowAttribute(target.Handle, Win32.DWMWA_EXTENDED_FRAME_BOUNDS, out frame, size) != 0 &&
            !Win32.GetWindowRect(target.Handle, out frame))
            return false;
        rect = new Rectangle(client.X - frame.Left, client.Y - frame.Top, client.Width, client.Height);
        return true;
    }

    public static bool IsMinimized(WindowInfo target) => Win32.IsIconic(target.Handle);

    /// <summary>Restores a minimized game window and brings it to the front.</summary>
    public static void Restore(WindowInfo target)
    {
        if (Win32.IsIconic(target.Handle))
            Win32.ShowWindow(target.Handle, Win32.SW_RESTORE);
        Win32.SetForegroundWindow(target.Handle);
    }

    /// <summary>Un-minimizes the game window without taking the focus from the window in use.</summary>
    public static void RestoreQuietly(WindowInfo target)
    {
        if (Win32.IsIconic(target.Handle))
            Win32.ShowWindow(target.Handle, Win32.SW_SHOWNOACTIVATE);
    }

    public static Point ClientToScreen(WindowInfo target, Point client)
    {
        var p = new Win32.POINT { X = client.X, Y = client.Y };
        Win32.ClientToScreen(target.Handle, ref p);
        return new Point(p.X, p.Y);
    }
}
