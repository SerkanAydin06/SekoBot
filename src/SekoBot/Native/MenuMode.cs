using System.Runtime.InteropServices;

namespace SekoBot.Native;

/// <summary>
/// A window standing in its Alt menu (the system menu's keyboard mode). The game draws nothing and plays nothing while its
/// window is in it, and it stays there until a key or a click ends it: seen 2027-01-02 04:28, the Alt tapped to bring the
/// game forward reached the game itself and it stood still from then on.
/// </summary>
internal static class MenuMode
{
    private const ushort VkMenu = 0x12;
    /// <summary>A key code that belongs to no key: pressed while Alt is down, Windows doesn't take the Alt for "open the menu".</summary>
    private const ushort VkNothing = 0xE8;
    private const int InMenuMode = 0x4, SystemMenuMode = 0x8;
    private const uint WmCancelMode = 0x001F;

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int Size, Flags;
        public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);

    /// <summary>The Alt tap after which Windows lets a program bring a window forward, harmless to whichever window gets it.</summary>
    internal static Win32.INPUT[] AltTap()
    {
        static Win32.INPUT Key(ushort key, bool up)
        {
            var input = new Win32.INPUT { type = Win32.INPUT_KEYBOARD };
            input.u.ki.wVk = key;
            input.u.ki.dwFlags = up ? Win32.KEYEVENTF_KEYUP : 0;
            return input;
        }
        return [Key(VkMenu, false), Key(VkNothing, false), Key(VkNothing, true), Key(VkMenu, true)];
    }

    internal static void TapAlt()
    {
        var keys = AltTap();
        Win32.SendInput((uint)keys.Length, keys, Marshal.SizeOf<Win32.INPUT>());
    }

    /// <summary>Whether the window's thread stands in a menu. Only asks Windows, the program isn't touched.</summary>
    internal static bool On(nint window)
    {
        uint thread = Win32.GetWindowThreadProcessId(window, out _);
        var info = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        return thread != 0 && GetGUIThreadInfo(thread, ref info) && (info.Flags & (InMenuMode | SystemMenuMode)) != 0;
    }

    /// <summary>The menu closed (the message Windows itself sends for it), nothing pressed or clicked.</summary>
    internal static void End(nint window) => Win32.PostMessage(window, WmCancelMode, 0, 0);
}
