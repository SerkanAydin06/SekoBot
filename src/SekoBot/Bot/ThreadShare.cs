using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SekoBot.Bot;

/// <summary>Which of PARDUS' threads work, by Windows' own count: half of what it took of the processor was in none of the
/// jobs <see cref="WorkShare"/> knows (2026-12-24), so the clean-up of memory, the compiler and Windows' own threads in here show too.</summary>
internal static class ThreadShare
{
    /// <summary>Every thread's work so far.</summary>
    public static Dictionary<int, TimeSpan> Now()
    {
        var all = new Dictionary<int, TimeSpan>();
        using var me = Process.GetCurrentProcess();
        foreach (ProcessThread t in me.Threads)
            using (t)
                try { all[t.Id] = t.TotalProcessorTime; }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException) { }
        return all;
    }

    /// <summary>"temizlik 9,2, havuz 31": thousandths of a second of each second, the most first; threads that ended meanwhile are not in it.</summary>
    public static string Line(Dictionary<int, TimeSpan> before, TimeSpan over) => over <= TimeSpan.Zero ? "" : Line(
        Now().Select(t => (Name: NameOf(t.Key), Work: t.Value - before.GetValueOrDefault(t.Key))), over);

    internal static string Line(IEnumerable<(string Name, TimeSpan Work)> threads, TimeSpan over) => string.Join(", ", threads.GroupBy(t => t.Name)
        .Select(g => (Name: g.Key, Ms: g.Sum(t => t.Work.TotalMilliseconds) / over.TotalSeconds, Many: g.Count())).Where(g => g.Ms >= 0.5).OrderByDescending(g => g.Ms).Take(8)
        .Select(g => $"{g.Name}{(g.Many > 1 ? $" ({g.Many})" : "")} {g.Ms:0.#}"));

    private static string NameOf(int id)
    {
        nint thread = OpenThread(0x0800, false, (uint)id);
        if (thread == 0)
            return "?";
        nint text = 0;
        try
        {
            string name = GetThreadDescription(thread, out text) >= 0 && text != 0 ? Marshal.PtrToStringUni(text) ?? "" : "";
            return name.Length == 0 ? "adsız" : name;
        }
        finally
        {
            if (text != 0)
                LocalFree(text);
            CloseHandle(thread);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint OpenThread(uint access, bool inherit, uint id);
    [DllImport("kernel32.dll")] private static extern int GetThreadDescription(nint thread, out nint text);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
}
