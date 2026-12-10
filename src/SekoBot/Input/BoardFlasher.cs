namespace SekoBot.Input;

/// <summary>
/// Puts the board's program on it: the RP2040 held with BOOT while plugged in shows as a small USB drive ("RPI-RP2",
/// INFO_UF2.TXT on it); the program (kart.uf2, inside PARDUS) copied there, the board starts it by itself.
/// </summary>
internal static class BoardFlasher
{
    /// <summary>The program inside PARDUS (null in a build without it).</summary>
    internal static byte[]? Program()
    {
        using var stream = typeof(BoardFlasher).Assembly.GetManifestResourceStream("kart.uf2");
        if (stream == null)
            return null;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>Whether this is the drive of a board waiting for its program (by its INFO_UF2.TXT).</summary>
    internal static bool IsBootDrive(string? info) =>
        info != null && info.Contains("UF2 Bootloader", StringComparison.OrdinalIgnoreCase)
        && (info.Contains("RPI-RP2", StringComparison.OrdinalIgnoreCase) || info.Contains("RP2040", StringComparison.OrdinalIgnoreCase));

    /// <summary>The drives of boards waiting for their program.</summary>
    internal static List<string> BootDrives()
    {
        var found = new List<string>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady || drive.DriveType != DriveType.Removable)
                    continue;
                string info = Path.Combine(drive.RootDirectory.FullName, "INFO_UF2.TXT");
                if (File.Exists(info) && IsBootDrive(File.ReadAllText(info)))
                    found.Add(drive.RootDirectory.FullName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return found;
    }

    /// <summary>The program put on the board: what happened, to tell the user.</summary>
    internal static string Flash()
    {
        if (Program() is not { } program)
            return "Bu PARDUS sürümünde kart programı yok; güncellemeden sonra yeniden dene.";
        var drives = BootDrives();
        if (drives.Count == 0)
            return "Programlanacak kart bulunamadı. Karttaki BOOT düğmesine basılı tutarak kartı USB'ye tak, " +
                   "bilgisayarda RPI-RP2 adlı bir sürücü görününce düğmeyi bırak ve yeniden dene.";
        if (drives.Count > 1)
            return "Birden fazla kart programlanmayı bekliyor; yalnızca birini takılı bırak.";
        try
        {
            File.WriteAllBytes(Path.Combine(drives[0], "kart.uf2"), program);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The board restarts as soon as the program is in: the end of the copy may report an error.
            if (BootDrives().Count > 0)
                return "Kart programlanamadı: " + ex.Message;
        }
        UsbBoard.CloseShared();
        return "✅ Kart programlandı. Kart birkaç saniye içinde klavye ve fare olarak açılacak; Windows ilk seferde sürücüsünü kendisi kurar.";
    }
}
