using System.Diagnostics;
using System.Text.RegularExpressions;

namespace SekoBot.Native;

/// <summary>This computer's virtual machines (VMware Workstation): which there are, which run, on and off. Nothing of the machines' own
/// files is changed; the list is VMware's, the Windows name inside comes from its address server's notes (by the network card's address).</summary>
internal static partial class Machines
{
    /// <param name="Host">The computer's name inside, as its PARDUS tells it; "" not known.</param>
    internal sealed record Machine(string Name, string File, bool On, string Host);

    private static readonly string Tool = new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles }
        .Select(f => Path.Combine(Environment.GetFolderPath(f), "VMware", "VMware Workstation", "vmrun.exe")).FirstOrDefault(File.Exists) ?? "";

    public static bool Here => Tool.Length > 0;

    [GeneratedRegex(@"^\s*(vmlist\d+)\.(config|DisplayName)\s*=\s*""(.*)""", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex Listed();
    [GeneratedRegex(@"^\s*ethernet0\.(?:generatedAddress|address)\s*=\s*""([0-9a-fA-F:]{17})""", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex Card();
    [GeneratedRegex(@"hardware ethernet ([0-9a-fA-F:]{17});[^}]*?client-hostname ""([^""]+)""")]
    private static partial Regex Lease();

    internal static List<(string Name, string File)> ParseInventory(string text) =>
        [.. Listed().Matches(text).GroupBy(m => m.Groups[1].Value, StringComparer.OrdinalIgnoreCase).Select(g => (
                Name: g.FirstOrDefault(m => m.Groups[2].Value.Equals("DisplayName", StringComparison.OrdinalIgnoreCase))?.Groups[3].Value.Trim() ?? "",
                File: g.FirstOrDefault(m => m.Groups[2].Value.Equals("config", StringComparison.OrdinalIgnoreCase))?.Groups[3].Value.Trim() ?? ""))
            .Where(m => m.File.EndsWith(".vmx", StringComparison.OrdinalIgnoreCase)).Select(m => (m.Name.Length > 0 ? m.Name : Path.GetFileNameWithoutExtension(m.File), m.File))];

    internal static string CardOf(string vmx) => Card().Matches(vmx).LastOrDefault()?.Groups[1].Value.ToLowerInvariant() ?? "";

    /// <summary>The Windows name each network card last gave itself.</summary>
    internal static Dictionary<string, string> ParseLeases(string text)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Lease().Matches(text))
            names[m.Groups[1].Value.ToLowerInvariant()] = m.Groups[2].Value;
        return names;
    }

    internal static HashSet<string> ParseRunning(string text) =>
        [.. text.Split('\n').Select(l => l.Trim().ToLowerInvariant()).Where(l => l.EndsWith(".vmx", StringComparison.Ordinal))];

    /// <summary>Every machine whose file is there, by name. (Takes a moment: not on the window's thread.)</summary>
    public static List<Machine> All()
    {
        string list = Read(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VMware", "inventory.vmls"));
        var names = ParseLeases(Read(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "VMware", "vmnetdhcp.leases")));
        var running = Running();
        return [.. ParseInventory(list).Where(m => File.Exists(m.File)).DistinctBy(m => m.File.ToLowerInvariant())
            .Select(m => new Machine(m.Name, m.File, running.Contains(m.File.ToLowerInvariant()), names.GetValueOrDefault(CardOf(Read(m.File)), "")))
            .OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public static HashSet<string> Running() => ParseRunning(Run("list", 20).Text);

    /// <summary>Null: done; else what went wrong.</summary>
    public static string? Start(string file) => Run($"start \"{file}\" gui", 120) is var (ok, text) && ok ? null : Wrong(text);

    /// <summary>The power cut, as a held power button does.</summary>
    public static string? CutPower(string file) => Run($"stop \"{file}\" hard", 90) is var (ok, text) && ok ? null : Wrong(text);

    private static string Wrong(string text) => text.Trim() is { Length: > 0 } said ? said.ReplaceLineEndings(" ") : "VMware cevap vermedi";

    private static (bool Ok, string Text) Run(string words, int seconds)
    {
        if (!Here)
            return (false, "VMware bulunamadı");
        try
        {
            using var run = Process.Start(new ProcessStartInfo(Tool, "-T ws " + words) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
            var text = run.StandardOutput.ReadToEndAsync();
            if (!run.WaitForExit(seconds * 1000))
            {
                run.Kill(); // the asking, not the machine
                return (false, "VMware cevap vermedi");
            }
            return (run.ExitCode == 0, text.Wait(2000) ? text.Result : "");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            return (false, ex.Message);
        }
    }

    private static string Read(string file)
    {
        try
        {
            if (!File.Exists(file))
                return "";
            using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(f);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }
}
