namespace SekoBot.Bot;

/// <summary>
/// The screens PARDUS keeps to look into a fault go by themselves after three days (the user, 2026-12-17: they had
/// piled up to 22 GB). Only pictures in these folders; the user's settings, maps and item pictures lie elsewhere.
/// </summary>
internal static class OldPictures
{
    internal static readonly string[] Folders = ["ekran-uyumsuz", "pencere-ornek", "sayim", "konum-ornek"];
    internal static readonly TimeSpan KeepFor = TimeSpan.FromDays(3);
    private static readonly TimeSpan Every = TimeSpan.FromHours(6);

    /// <summary>The market boxes not read yet: still needed for the stall reader.</summary>
    private const string Needed = "pazar-okunamadi-";

    /// <summary>Now and every six hours, on another thread.</summary>
    public static void KeepClean(string data) => Background.Run(() => Background.SuperviseAsync(async stop =>
    {
        while (true)
        {
            Clean(data, DateTime.UtcNow);
            if (Directory.Exists(PlayerVideos.Folder))
                PlayerVideos.Trim(PlayerVideos.Folder, PlayerVideos.MostBytes);
            await Task.Delay(Every, stop);
        }
    }, "Eski resimleri temizleme", CancellationToken.None), "Eski resimleri temizleme");

    /// <summary>Deletes the pictures older than <see cref="KeepFor"/>; returns how many.</summary>
    internal static int Clean(string data, DateTime nowUtc)
    {
        int gone = 0;
        foreach (string folder in Folders.Select(f => Path.Combine(data, f)).Where(Directory.Exists))
            try
            {
                foreach (string file in Directory.GetFiles(folder, "*.png", SearchOption.AllDirectories))
                    try
                    {
                        if (Path.GetFileName(file).StartsWith(Needed, StringComparison.Ordinal) || nowUtc - File.GetLastWriteTimeUtc(file) < KeepFor)
                            continue;
                        File.Delete(file);
                        gone++;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return gone;
    }
}
