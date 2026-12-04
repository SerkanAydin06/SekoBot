using System.Diagnostics;

namespace SekoBot.Native;

/// <summary>
/// Every <see cref="Process"/> object holds an open Windows handle until it is disposed. PARDUS runs for days and looks
/// at processes on timers: one left open per call adds up. Starting and looking at processes goes through here, so every
/// object made is closed, the ones not picked too.
/// </summary>
internal static class Processes
{
    /// <summary>Starts a program or opens a file / folder (through the shell); nothing of it is kept.</summary>
    /// <exception cref="System.ComponentModel.Win32Exception">The file is missing or Windows refused to open it.</exception>
    public static void Open(ProcessStartInfo start)
    {
        using var _ = Process.Start(start);
    }

    /// <summary>Whether a running process of that name passes <paramref name="test"/>; every one looked at is closed.</summary>
    public static bool Any(string name, Func<Process, bool> test) => Find(name, p => test(p) ? true : (bool?)null) == true;

    /// <summary>
    /// The first value <paramref name="pick"/> gives for a running process of that name (null: none). All processes of
    /// that name are closed afterwards, the ones after the match included.
    /// </summary>
    public static T? Find<T>(string name, Func<Process, T?> pick) where T : struct
    {
        Process[] all = Process.GetProcessesByName(name);
        try
        {
            foreach (var process in all)
                if (pick(process) is { } value)
                    return value;
            return null;
        }
        finally
        {
            foreach (var process in all)
                process.Dispose();
        }
    }
}
