namespace SekoBot.Input;

/// <summary>A way of sending the keys and the mouse that the game takes for real ones: the Interception driver or the
/// USB board (<see cref="InputDriver"/>). Each one throws <see cref="InvalidOperationException"/> when it can't send.</summary>
internal interface IInputDriver : IDisposable
{
    void Send(Keys key, bool down, nint layout);
    void Move(Point screen, nint window);
    void Button(bool right, bool down, Point expected, nint window);
}

/// <summary>Which way the keys go (the setting; changed when PARDUS opens again).</summary>
internal enum InputWay { Normal, Interception, Board }

internal static class InputDriver
{
    internal static InputWay Way { get; set; }

    /// <summary>Keys sent by a driver (not Windows' own SendInput).</summary>
    internal static bool Enabled => Way != InputWay.Normal;

    internal static IInputDriver Open() => Way == InputWay.Board ? new UsbBoardInput() : new InterceptionKeyboard();

    internal static string Name => Way switch { InputWay.Board => "USB kart", InputWay.Interception => "Interception", _ => "Normal girdi" };
}
