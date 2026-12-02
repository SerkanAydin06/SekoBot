namespace SekoBot.Input;

internal static class PressTime
{
    // Keep a profile's calibrated duration close to its setting, including zero.
    internal static int Vary(int milliseconds)
    {
        int spread = Math.Min(80, milliseconds / 10);
        return milliseconds + Random.Shared.Next(-spread, spread + 1);
    }

    // Two samples favor the middle of each tested interval while still allowing its endpoints.
    private static int Duration(int min, int max) =>
        (Random.Shared.Next(min, max + 1) + Random.Shared.Next(min, max + 1)) / 2;

    internal static int Tap() => Duration(90, 150);
    internal static int Button(bool fast) => fast ? Duration(120, 180) : Duration(250, 340);

    internal static async Task HoldAsync(Action<bool> press, int milliseconds, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        press(true);
        try { await Task.Delay(milliseconds, token); }
        finally { press(false); }
    }
}
