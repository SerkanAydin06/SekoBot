using System.IO.Ports;
using System.Text;
using Microsoft.Win32;
using SekoBot.Native;

namespace SekoBot.Input;

/// <summary>
/// The USB board (an RP2040: Raspberry Pi Pico, Waveshare RP2040-Zero, with the program in firmware/kart): Windows
/// takes it for a real USB keyboard and mouse; PARDUS tells it what to press over its serial line, a line each
/// ("k 1 29": the key with usage 29 down; "m X Y": the mouse to X, Y; "b 0 1": the left button down; see main.c).
/// One line open for the whole PARDUS (only one program can hold a serial port), shared by all its senders.
/// </summary>
internal sealed class UsbBoard : IDisposable
{
    /// <summary>The board's USB ids (Raspberry Pi's vendor id, our own product id).</summary>
    internal const string UsbId = "VID_2E8A&PID_5044";
    internal const string Hello = "HID-OK"; // the board's answer to "?" (firmware/kart/main.c)
    private static readonly object Gate = new();
    private static UsbBoard? _shared;

    private readonly SerialPort _port;
    private readonly System.Threading.Timer _alive;
    private bool _gone;

    /// <summary>The board, opened once (found again after it was pulled out).</summary>
    internal static UsbBoard Shared
    {
        get
        {
            lock (Gate)
            {
                if (_shared is { _gone: false })
                    return _shared;
                _shared?.Dispose();
                _shared = null;
                _shared = Connect();
                return _shared;
            }
        }
    }

    private UsbBoard(SerialPort port)
    {
        _port = port;
        // "Still there" every second: the board lets everything go after 3 s of silence (PARDUS stopped or crashed).
        _alive = new System.Threading.Timer(_ => { try { Write("h"); } catch (InvalidOperationException) { } }, null, 1000, 1000);
    }

    /// <summary>The serial ports Windows gave the board (it may have been given another one after being moved).</summary>
    internal static List<string> Ports()
    {
        var ports = new List<string>();
        try
        {
            using var usb = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB");
            if (usb == null)
                return ports;
            foreach (string name in usb.GetSubKeyNames())
            {
                if (!name.StartsWith(UsbId, StringComparison.OrdinalIgnoreCase))
                    continue;
                using var device = usb.OpenSubKey(name);
                if (device == null)
                    continue;
                foreach (string instance in device.GetSubKeyNames())
                {
                    using var parameters = device.OpenSubKey(instance + @"\Device Parameters");
                    if (parameters?.GetValue("PortName") is string port && !ports.Contains(port))
                        ports.Add(port);
                }
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        return ports;
    }

    private static UsbBoard Connect()
    {
        var present = new HashSet<string>(SerialPort.GetPortNames(), StringComparer.OrdinalIgnoreCase);
        var ports = Ports().Where(present.Contains).ToList();
        if (ports.Count == 0)
            throw new InvalidOperationException("USB kart bulunamadı: kart takılı mı, programı yüklendi mi (Ayarlar → Tuşlar → Kartı programla)?");
        string? why = null;
        foreach (string name in ports)
        {
            var port = new SerialPort(name, 115200) { DtrEnable = true, RtsEnable = true, ReadTimeout = 500, WriteTimeout = 500, NewLine = "\n", Encoding = Encoding.ASCII };
            try
            {
                port.Open();
                port.DiscardInBuffer();
                port.Write("\n?\n");
                var until = DateTime.UtcNow.AddSeconds(1.5);
                while (DateTime.UtcNow < until)
                {
                    string line;
                    try { line = port.ReadLine().Trim(); }
                    catch (TimeoutException) { continue; }
                    if (line.StartsWith(Hello, StringComparison.Ordinal))
                    {
                        port.Write("r\n");
                        return new UsbBoard(port);
                    }
                }
                why = $"{name} cevap vermedi";
            }
            catch (UnauthorizedAccessException)
            {
                why = $"{name} başka bir programda açık (başka bir PARDUS kartı kullanıyor olabilir)";
            }
            catch (IOException ex)
            {
                why = $"{name}: {ex.Message}";
            }
            port.Dispose();
        }
        throw new InvalidOperationException($"USB kart açılamadı ({why}).");
    }

    /// <summary>One order to the board; the board pulled out: told, found again with the next one.</summary>
    internal void Write(string line)
    {
        lock (Gate)
        {
            if (_gone)
                throw new InvalidOperationException("USB kart çıkarıldı ya da cevap vermiyor.");
            try { _port.Write(line + "\n"); }
            catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException or UnauthorizedAccessException)
            {
                _gone = true;
                throw new InvalidOperationException("USB kart çıkarıldı ya da cevap vermiyor.", ex);
            }
        }
    }

    public void Dispose()
    {
        _alive.Dispose();
        _gone = true;
        try
        {
            if (_port.IsOpen)
                _port.Write("r\n");
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException or UnauthorizedAccessException) { }
        _port.Dispose();
    }

    /// <summary>PARDUS closing: the board let go of everything.</summary>
    internal static void CloseShared()
    {
        lock (Gate)
        {
            _shared?.Dispose();
            _shared = null;
        }
    }

    /// <summary>A point of the screen as the board's mouse goes (0..32767 over the area it covers): the middle of the pixel.</summary>
    internal static (int X, int Y) Absolute(Point screen, Rectangle area)
    {
        static int One(int pixel, int start, int length) =>
            (int)Math.Clamp(((pixel - start) * 2L + 1) * 32768 / (2L * Math.Max(1, length)), 0, 32767);
        return (One(screen.X, area.Left, area.Width), One(screen.Y, area.Top, area.Height));
    }
}

/// <summary>The board as a sender (<see cref="IInputDriver"/>); disposing it leaves the shared line open.</summary>
internal sealed class UsbBoardInput : IInputDriver
{
    private readonly UsbBoard _board = UsbBoard.Shared;
    /// <summary>Windows spreads an absolute mouse over the main screen, or over all screens together: which one is
    /// found by the first moves (the cursor read back).</summary>
    private static bool? _overAllScreens;

    public void Send(Keys key, bool down, nint layout)
    {
        uint scan = MapVirtualKeyEx((uint)(key & Keys.KeyCode), 4, layout);
        byte usage = HidKeys.Usage(scan);
        if (usage == 0)
            throw new InvalidOperationException($"{key} tuşu USB kartla gönderilemiyor.");
        _board.Write($"k {(down ? 1 : 0)} {usage}");
    }

    public void Move(Point screen, nint window)
    {
        if (Win32.GetForegroundWindow() != window)
            throw new InvalidOperationException("Fare hareketi için hedef pencere önde olmalı.");
        foreach (bool all in _overAllScreens is bool known ? [known] : new[] { false, true })
        {
            var area = all ? SystemInformation.VirtualScreen : Screen.PrimaryScreen?.Bounds ?? SystemInformation.VirtualScreen;
            var (x, y) = UsbBoard.Absolute(screen, area);
            _board.Write($"m {x} {y}");
            if (Arrived(screen))
            {
                _overAllScreens = all;
                return;
            }
        }
    }

    /// <summary>The cursor at the point within a moment (a pixel off is the rounding).</summary>
    private static bool Arrived(Point screen)
    {
        var until = DateTime.UtcNow.AddMilliseconds(80);
        do
        {
            if (Win32.GetCursorPos(out var cursor) && Math.Abs(cursor.X - screen.X) <= 1 && Math.Abs(cursor.Y - screen.Y) <= 1)
                return true;
            Thread.Sleep(4);
        }
        while (DateTime.UtcNow < until);
        return false;
    }

    public void Button(bool right, bool down, Point expected, nint window)
    {
        if (down && (Win32.GetForegroundWindow() != window || !Win32.GetCursorPos(out var cursor)
            || Math.Abs(cursor.X - expected.X) > 1 || Math.Abs(cursor.Y - expected.Y) > 1 || !TouchTap.Shows(window, expected)))
            throw new InvalidOperationException("Fare hedefi değişti; tıklama iptal edildi.");
        _board.Write($"b {(right ? 1 : 0)} {(down ? 1 : 0)}");
    }

    public void Dispose() { }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "MapVirtualKeyExW")]
    private static extern uint MapVirtualKeyEx(uint key, uint mode, nint layout);
}
