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
}
