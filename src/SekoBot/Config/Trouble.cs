namespace SekoBot.Config;

/// <summary>
/// Problems that used to be swallowed silently (a file that could not be saved or read): written to the log, each
/// at most once every 10 minutes. Told before the window is up are kept and given to it when it listens.
/// </summary>
internal static class Trouble
{
    private static readonly object Gate = new();
    private static readonly List<string> Waiting = [];
    private static readonly Dictionary<string, DateTime> ToldAt = [];
    private static Action<string>? _listener;

    /// <summary>Where problems go (the window's log); the ones told before are given at once.</summary>
    public static void Listen(Action<string> listener)
    {
        string[] waiting;
        lock (Gate)
        {
            _listener = listener;
            waiting = [.. Waiting];
            Waiting.Clear();
        }
        foreach (string text in waiting)
            listener(text);
    }

    public static void Tell(string what, Exception? ex = null)
    {
        string text = "⚠ " + what + (ex != null ? $" ({ex.Message})" : "");
        Action<string>? listener;
        lock (Gate)
        {
            if (ToldAt.TryGetValue(what, out var at) && DateTime.Now - at < TimeSpan.FromMinutes(10))
                return;
            ToldAt[what] = DateTime.Now;
            listener = _listener;
            if (listener == null)
            {
                if (Waiting.Count < 50)
                    Waiting.Add(text);
                return;
            }
        }
        try { listener(text); }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { }
    }

    /// <summary>
    /// A file's text; held by another program for a moment, it is waited for (<paramref name="tries"/> times 100 ms). What
    /// can't be read once was taken for "nothing there", and the next save wrote that over the user's data.
    /// </summary>
    public static string ReadPatiently(string path, int tries = 10)
    {
        for (int i = 1; ; i++)
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(file);
                return reader.ReadToEnd();
            }
            catch (Exception ex) when (i < tries && ex is (IOException or UnauthorizedAccessException) and not (FileNotFoundException or DirectoryNotFoundException)) { Thread.Sleep(100); }
    }

    /// <summary>Writes a file whole or not at all (a crash mid-way leaves the old one, never half a file).</summary>
    public static void WriteSafely(string path, string text)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using var writer = new StreamWriter(file, new System.Text.UTF8Encoding(false), leaveOpen: true);
                writer.Write(text);
                writer.Flush();
                file.Flush(flushToDisk: true);
            }
            // Somebody reading the old one just now (another PARDUS, the pool, an antivirus) lets go in a moment.
            for (int i = 1; ; i++)
                try
                {
                    File.Move(temp, path, overwrite: true);
                    break;
                }
                catch (Exception ex) when (i < 6 && ex is (IOException or UnauthorizedAccessException)) { Thread.Sleep(50); }
        }
        finally
        {
            try { File.Delete(temp); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
