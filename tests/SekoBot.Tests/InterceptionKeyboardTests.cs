using System.Runtime.InteropServices;
using SekoBot.Input;
using Xunit;

namespace SekoBot.Tests;

public class InterceptionKeyboardTests
{
    [Theory]
    [InlineData(0x1e, true, 0x1e, 0)]
    [InlineData(0x1c, false, 0x1c, 1)]
    [InlineData(0xe04b, true, 0x4b, 2)]
    [InlineData(0xe04b, false, 0x4b, 3)]
    [InlineData(0xe145, false, 0x45, 5)]
    public void Encodes_keyboard_strokes(int scan, bool down, int code, int flags)
    {
        var stroke = InterceptionKeyboard.Encode((uint)scan, down);
        Assert.Equal((ushort)code, stroke.Code);
        Assert.Equal((ushort)flags, stroke.State);
        Assert.Equal(8, Marshal.SizeOf<InterceptionKeyboard.Stroke>());
    }

    [Theory]
    [InlineData(-1920, 0)]
    [InlineData(-1, 1919)]
    [InlineData(0, 1920)]
    [InlineData(1919, 3839)]
    public void Driver_mouse_targets_the_correct_virtual_desktop_pixel(int screenX, int pixelX)
    {
        var stroke = InterceptionKeyboard.Position(new Point(screenX, 500), new Rectangle(-1920, 0, 3840, 1080));
        Assert.Equal(pixelX, stroke.X * 3840 / 65536);
        Assert.Equal(500, stroke.Y * 1080 / 65536);
        Assert.Equal((ushort)3, stroke.Flags);
        Assert.Equal(20, Marshal.SizeOf<InterceptionKeyboard.MouseStroke>());
    }
}
