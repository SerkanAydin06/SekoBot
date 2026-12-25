namespace SekoBot.Bot;

/// <summary>The disk of PARDUS's own data running full: told before the game, the machines or the logs stop for it.</summary>
internal static class DiskWatch
{
    private const double Gb = 1024d * 1024 * 1024;
    internal static readonly TimeSpan Again = TimeSpan.FromHours(24);

    /// <summary>Little: under 20 GB, on a small disk (a machine's) under a tenth of it.</summary>
    internal static bool Low(long free, long size) => free < Math.Min(20 * Gb, size / 10d);

    /// <summary>What to tell, if anything: once a day while it is low, sooner when half of what was told is gone too.</summary>
    /// <param name="told">When it was told last and how much was free then.</param>
    public static string? Say(string machine, string drive, long free, long size, (DateTime At, long Free)? told, DateTime now)
    {
        if (!Low(free, size) || told is { } last && now - last.At < Again && free > last.Free / 2)
            return null;
        return $"💽 Diskte yer azaldı ({machine}, {drive.TrimEnd('\\')}): {free / Gb:0.#} GB boş, toplam {size / Gb:0} GB. Dolarsa oyun ve kayıtlar durabilir; gereksiz dosyaları silmek iyi olur.";
    }
}
