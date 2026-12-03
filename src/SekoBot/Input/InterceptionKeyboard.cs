using System.Runtime.InteropServices;
using SekoBot.Native;

namespace SekoBot.Input;

// Each executor owns a context. Select an attached keyboard without intercepting user input.
internal sealed class InterceptionKeyboard : IDisposable
{
    internal static bool Enabled { get; set; }
    private nint _context;
    private readonly int _device, _mouse;

    [StructLayout(LayoutKind.Sequential)]
    internal struct Stroke
    {
        public ushort Code;
        public ushort State;
        public uint Information;
    }

    internal InterceptionKeyboard()
    {
        try
        {
            _context = interception_create_context();
            if (_context != 0)
            {
                var id = new byte[1024];
                for (int device = 1; device <= 10; device++)
                    if (interception_get_hardware_id(_context, device, id, (uint)id.Length) > 0)
                    {
                        _device = device;
                        break;
                    }
                for (int device = 11; device <= 20; device++)
                    if (interception_get_hardware_id(_context, device, id, (uint)id.Length) > 0)
                    {
                        _mouse = device;
                        break;
                    }
                if (_device != 0 && _mouse != 0) return;
            }
            throw new InvalidOperationException("Interception sürücüsü veya bağlı klavye/fare bulunamadı.");
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            throw new InvalidOperationException("EXE yanında resmi x64 interception.dll ve kurulu Interception sürücüsü gerekiyor.", ex);
        }
        finally { if (_device == 0 || _mouse == 0) Dispose(); }
    }

    internal static Stroke Encode(uint mapped, bool down)
    {
        if ((mapped & 255) == 0) throw new InvalidOperationException("Tuşun tarama kodu bulunamadı.");
        return new Stroke { Code = (ushort)(mapped & 255),
            State = (ushort)((down ? 0 : 1) | ((mapped >> 8) switch { 0xe0 => 2, 0xe1 => 4, _ => 0 })) };
    }

    internal void Send(Keys key, bool down, nint layout)
    {
        var stroke = Encode(MapVirtualKeyEx((uint)(key & Keys.KeyCode), 4, layout), down);
        if (interception_send(_context, _device, ref stroke, 1) != 1)
            throw new InterceptionSendException("Interception tuşu gönderemedi.");
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseStroke
    {
        public ushort State, Flags;
        public short Rolling;
        public int X, Y;
        public uint Information;
    }

    internal static MouseStroke Position(Point screen, Rectangle desktop)
    {
        static int Absolute(int pixel, int start, int length) =>
            (int)Math.Clamp(((long)pixel - start) * 65536 / Math.Max(1, length)
                + 32768 / Math.Max(1, length), 0, 65535);
        return new MouseStroke { Flags = 3, X = Absolute(screen.X, desktop.Left, desktop.Width),
            Y = Absolute(screen.Y, desktop.Top, desktop.Height) };
    }

    internal void Move(Point screen, nint window)
    {
        if (Win32.GetForegroundWindow() != window)
            throw new InvalidOperationException("Fare hareketi için hedef pencere önde olmalı.");
        SendMouse(Position(screen, SystemInformation.VirtualScreen));
    }

    internal void Button(bool right, bool down, Point expected, nint window)
    {
        if (down && (Win32.GetForegroundWindow() != window || !Win32.GetCursorPos(out var cursor)
            || cursor.X != expected.X || cursor.Y != expected.Y || !TouchTap.Shows(window, expected)))
            throw new InvalidOperationException("Fare hedefi değişti; tıklama iptal edildi.");
        SendMouse(new MouseStroke { State = (ushort)(right ? (down ? 4 : 8) : (down ? 1 : 2)) });
    }

    private void SendMouse(MouseStroke stroke)
    {
        if (SendMouseStroke(_context, _mouse, ref stroke, 1) != 1)
            throw new InterceptionSendException("Interception fare girdisini gönderemedi.");
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory)]
    [DllImport("interception.dll", EntryPoint = "interception_send", CallingConvention = CallingConvention.Cdecl)]
    private static extern int SendMouseStroke(nint context, int device, ref MouseStroke stroke, uint count);

    internal static nint Layout(nint window) => GetKeyboardLayout(Win32.GetWindowThreadProcessId(window, out _));

    public void Dispose()
    {
        if (_context == 0) return;
        interception_destroy_context(_context);
        _context = 0;
    }

    [DllImport("user32.dll")] private static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyExW")] private static extern uint MapVirtualKeyEx(uint key, uint mode, nint layout);
    [DllImport("user32.dll", EntryPoint = "VkKeyScanExW", CharSet = CharSet.Unicode)] internal static extern short Character(char value, nint layout);

    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory)]
    [DllImport("interception.dll", CallingConvention = CallingConvention.Cdecl)] private static extern nint interception_create_context();
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory)]
    [DllImport("interception.dll", CallingConvention = CallingConvention.Cdecl)] private static extern void interception_destroy_context(nint context);
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory)]
    [DllImport("interception.dll", CallingConvention = CallingConvention.Cdecl)] private static extern uint interception_get_hardware_id(nint context, int device, [Out] byte[] buffer, uint bytes);
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory)]
    [DllImport("interception.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int interception_send(nint context, int device, ref Stroke stroke, uint count);
}

internal sealed class InterceptionSendException(string message) : InvalidOperationException(message) { }
