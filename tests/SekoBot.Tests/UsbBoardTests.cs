using SekoBot.Input;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The USB board: the keys as it sends them, the mouse's place, its drive waiting for the program.</summary>
public class UsbBoardTests
{
    [Theory]
    [InlineData(0x2C, 0x1D)]   // Z
    [InlineData(0x10, 0x14)]   // Q
    [InlineData(0x1E, 0x04)]   // A
    [InlineData(0x02, 0x1E)]   // 1
    [InlineData(0x39, 0x2C)]   // space
    [InlineData(0x01, 0x29)]   // Esc
    [InlineData(0x3B, 0x3A)]   // F1
    [InlineData(0x58, 0x45)]   // F12
    [InlineData(0x2A, 0xE1)]   // left shift
    [InlineData(0x1C, 0x28)]   // Enter
    [InlineData(0xE048, 0x52)] // up arrow
    [InlineData(0xE04B, 0x50)] // left arrow
    [InlineData(0xE01D, 0xE4)] // right ctrl
    public void A_scan_code_becomes_its_usb_key(uint scan, int usage) => Assert.Equal(usage, HidKeys.Usage(scan));

    [Fact]
    public void A_key_without_a_usb_key_is_told()
    {
        Assert.Equal(0, HidKeys.Usage(0));
        Assert.Equal(0, HidKeys.Usage(0xE1_1D));
    }

    [Fact]
    public void The_mouse_goes_to_the_middle_of_the_pixel()
    {
        var area = new Rectangle(0, 0, 1920, 1080);
        Assert.Equal((8, 15), UsbBoard.Absolute(new Point(0, 0), area));
        var (x, y) = UsbBoard.Absolute(new Point(1919, 1079), area);
        Assert.InRange(x, 32740, 32767);
        Assert.InRange(y, 32740, 32767);
        // Back to the pixel as Windows spreads 0..32767 over the screen.
        foreach (int px in new[] { 0, 1, 777, 1342, 1919 })
        {
            var (ax, _) = UsbBoard.Absolute(new Point(px, 0), area);
            Assert.Equal(px, ax * 1920 / 32768);
        }
        // A second screen left of the main one: the points kept inside.
        Assert.Equal((0, 15), UsbBoard.Absolute(new Point(-50, 0), area));
    }

    [Fact]
    public void The_drive_of_a_board_waiting_for_its_program_is_known()
    {
        Assert.True(BoardFlasher.IsBootDrive("UF2 Bootloader v3.0\r\nModel: Raspberry Pi RP2\r\nBoard-ID: RPI-RP2\r\n"));
        Assert.False(BoardFlasher.IsBootDrive("UF2 Bootloader v1.0\r\nModel: Some other board\r\n"));
        Assert.False(BoardFlasher.IsBootDrive(null));
    }

    [Fact]
    public void After_the_board_fails_the_farm_starts_again_by_itself_only_with_the_board()
    {
        // 2026-12-12 11:52: the board answered no more, the bot stopped and stayed stopped.
        Assert.True(SekoBot.UI.MainForm.RestartsAfterBoard(InputWay.Board, farming: true));
        Assert.False(SekoBot.UI.MainForm.RestartsAfterBoard(InputWay.Board, farming: false));
        Assert.False(SekoBot.UI.MainForm.RestartsAfterBoard(InputWay.Normal, farming: true));
    }
}
