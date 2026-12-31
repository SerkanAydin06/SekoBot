using System.Diagnostics;
using SekoBot.Update;
using Xunit;

namespace SekoBot.Tests;

public sealed class UpdateInstallerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("kurulum").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public async Task The_installer_starts_from_a_folder_with_a_space()
    {
        string folder = Directory.CreateDirectory(Path.Combine(_folder, "Ali Can (1) & Veli")).FullName;
        string script = Path.Combine(folder, "kur.cmd"), said = Path.Combine(folder, "dedi.txt");
        File.WriteAllText(script, "@echo off\r\n>\"%~dp0dedi.txt\" echo %~nx1^|%~nx2^|%~3\r\n");
        using var run = Process.Start(UpdateService.Installer(script, Path.Combine(folder, "PARDUS.exe"), Path.Combine(folder, "yeni 2.exe"), 1234))!;
        await run.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(0, run.ExitCode);
        Assert.Equal("PARDUS.exe|yeni 2.exe|1234", File.ReadAllText(said).Trim());
    }
}
