using System.Globalization;

namespace SekoBot.UI;

/// <summary>
/// A big number made short, the same in every window: "9.840", "46,1 bin", "345 bin", "1,26 Mn", "2,4 Mr". Thousands were
/// "B" on some pages and "bin" on others, while "b" typed as a price means milyar (<see cref="YangText"/>).
/// </summary>
internal static class Numbers
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    public static string Short(double v) => Math.Abs(v) switch
    {
        >= 999_500_000 => (v / 1e9).ToString("0.##", Tr) + " Mr",
        >= 999_500 and var n => (v / 1e6).ToString(n < 1e7 ? "0.##" : "0.#", Tr) + " Mn",
        >= 1e4 and var n => (v / 1e3).ToString(n < 99_950 ? "0.#" : "0", Tr) + " bin",
        _ => v.ToString("N0", Tr),
    };
}

/// <summary>A box's hint that stays while the box has the keyboard (<see cref="TextBoxBase"/>'s own goes away then): for a box that has it from the start.</summary>
internal static class StayingHint
{
    private const uint SetCueBanner = 0x1501;

    public static void Give(TextBox box, string text)
    {
        void Set()
        {
            nint hint = System.Runtime.InteropServices.Marshal.StringToHGlobalUni(text);
            Native.Win32.SendMessage(box.Handle, SetCueBanner, 1, hint);
            System.Runtime.InteropServices.Marshal.FreeHGlobal(hint);
        }
        box.HandleCreated += (_, _) => Set();
        if (box.IsHandleCreated)
            Set();
    }
}
