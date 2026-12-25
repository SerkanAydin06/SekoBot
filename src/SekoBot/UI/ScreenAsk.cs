using System.Drawing.Imaging;
using SekoBot.Capture;

namespace SekoBot.UI;

/// <summary>A machine's screen asked for through the shared pool: whose, and the asking's own mark (answered once).</summary>
internal sealed record ScreenWish(string Name, string Id);

/// <summary>
/// "Ekranı göster" (the user 2026-12-23): the picture of a bot's game, asked for from "Tüm günlükler" on the computer.
/// The window touches a small file beside the bot's log while it looks; whoever takes the machines' logs (this PARDUS or
/// another one here) answers the bot's next news with "the screen too", and the machine sends a picture a second as long as
/// it is told so. A machine the local network doesn't reach is asked through the pool: one picture an asking (each one
/// stays in the pool's history). Nothing is taken unless somebody looks.
/// </summary>
internal static class ScreenAsk
{
    public const string AskEnd = ".ekran-iste", ShotEnd = ".ekran.jpg", PoolFolder = "ekranlar";
    /// <summary>Not touched this long: nobody looks any more. Through the pool the asking waits longer.</summary>
    internal static readonly TimeSpan Looking = TimeSpan.FromSeconds(8), PoolWaits = TimeSpan.FromMinutes(12);
    internal const int MostBytes = 2 * 1024 * 1024;
    /// <summary>The longest side over the local network, and through the pool.</summary>
    internal const int LocalSide = 1600, PoolSide = 1280;
    /// <summary>Over the message server when several are shown side by side.</summary>
    internal const int ManySide = 960;

    /// <summary>The machine's own camera (set by the window): the longest side, the picture as JPEG.</summary>
    public static volatile Func<int, byte[]?>? Camera;

    // ── The computer: asking ──

    private static string AskFile(string folder, string name) => Path.Combine(folder, AllLogs.SafeName(name) + AskEnd);

    /// <summary>Looked at now (called again every few seconds while the picture shows).</summary>
    public static void Ask(string folder, string name) => Write(AskFile(folder, name), "");

    /// <summary>Asked for once through the pool.</summary>
    public static void AskPool(string folder, string name) =>
        Write(AskFile(folder, name), Environment.MachineName + "-" + DateTime.UtcNow.Ticks);

    public static void Stop(string folder, string name)
    {
        try { File.Delete(AskFile(folder, name)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void Write(string file, string text)
    {
        try { File.WriteAllText(file, text); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // the other PARDUS reads it: the next touch
    }

    /// <summary>Somebody looks at this bot's screen now.</summary>
    public static bool Wanted(string folder, string name)
    {
        var file = new FileInfo(AskFile(folder, name));
        return file.Exists && DateTime.UtcNow - file.LastWriteTimeUtc < Looking;
    }

    /// <summary>The bots whose screen a window shows now (not the ones asked through the pool).</summary>
    public static List<string> Looked(string folder)
    {
        try
        {
            return !Directory.Exists(folder) ? [] : [.. new DirectoryInfo(folder).GetFiles("*" + AskEnd)
                .Where(f => f.Length == 0 && DateTime.UtcNow - f.LastWriteTimeUtc < Looking).Select(f => f.Name[..^AskEnd.Length])];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>What to ask through the pool: not answered yet and not too old.</summary>
    public static ScreenWish[] Wishes(string folder, string poolRoot)
    {
        if (!Directory.Exists(folder))
            return [];
        var all = new List<ScreenWish>();
        try
        {
            foreach (var file in new DirectoryInfo(folder).GetFiles("*" + AskEnd))
            {
                if (file.Length == 0 || DateTime.UtcNow - file.LastWriteTimeUtc > PoolWaits)
                    continue;
                string name = file.Name[..^AskEnd.Length];
                if (new FileInfo(PoolShot(poolRoot, name)) is { Exists: true } shot && shot.LastWriteTimeUtc > file.LastWriteTimeUtc)
                    continue;
                all.Add(new(name, File.ReadAllText(file.FullName)));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return [.. all.OrderBy(w => w.Name, StringComparer.Ordinal)];
    }

    public static string LocalShot(string folder, string name) => Path.Combine(folder, AllLogs.SafeName(name) + ShotEnd);
    public static string PoolShot(string poolRoot, string name) => Path.Combine(poolRoot, PoolFolder, AllLogs.SafeName(name) + ".jpg");

    /// <summary>A picture that came: kept beside the bot's log (only a JPEG, only so big).</summary>
    public static bool Save(string file, byte[]? jpeg)
    {
        if (jpeg is not { Length: > 100 and <= MostBytes } || jpeg[0] != 0xFF || jpeg[1] != 0xD8)
            return false;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string part = file + ".yarim";
        File.WriteAllBytes(part, jpeg);
        File.Move(part, file, overwrite: true);
        return true;
    }

    // ── The machine: answering ──

    private static readonly HashSet<string> Answered = [];
    private static int _busy;

    /// <summary>A computer's asking that came through the pool: this bot's picture put into the pool (once an asking).</summary>
    public static void AnswerPool(IEnumerable<ScreenWish> wishes, string me, string poolRoot)
    {
        if (me.Length == 0 || Camera is not { } camera || wishes.FirstOrDefault(w => w.Name == AllLogs.SafeName(me) && !Answered.Contains(w.Id)) is not { } wish
            || Interlocked.Exchange(ref _busy, 1) == 1)
            return;
        Answered.Add(wish.Id);
        Task.Run(() =>
        {
            try { Save(PoolShot(poolRoot, me), camera(PoolSide)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Background.Quiet("Ekran resmi", ex); }
            finally { Volatile.Write(ref _busy, 0); }
        });
    }

    // ── The picture ──

    /// <summary>The game as it is now; without a game to show, the machine's desktop (only in a VMware machine: a
    /// computer somebody works at shows nothing else) or a card with the reason.</summary>
    public static byte[]? Take(Bot.BotEngine? engine, int side)
    {
        try
        {
            string why = "Oyun açık değil.";
            if (engine != null)
            {
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                if (!WindowService.IsAlive(engine.Window, out _))
                    why = "Oyun penceresi kapandı.";
                else if (engine.GameMinimized)
                    why = "Oyun penceresi küçültülmüş.";
                else
                {
                    why = "Oyundan görüntü alınamadı.";
                    for (int i = 0; i < 15 && engine.UsesWindowCapture; i++)
                    {
                        using var image = engine.CopyWindowFrameSince(now);
                        if (image != null)
                            return Jpeg(image, side);
                        Thread.Sleep(100);
                    }
                }
            }
            if (AllLogsNet.ComputerSeenFromHere() != null && Screen.PrimaryScreen is { } screen)
            {
                using var desk = new Bitmap(screen.Bounds.Width, screen.Bounds.Height, PixelFormat.Format24bppRgb);
                using (var g = Graphics.FromImage(desk))
                    g.CopyFromScreen(screen.Bounds.Location, Point.Empty, screen.Bounds.Size);
                return Jpeg(desk, side);
            }
            using var card = Card(why);
            return Jpeg(card, side);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.ExternalException)
        {
            return null; // the screen locked, the game just closing: the next one
        }
    }

    private static Bitmap Card(string text)
    {
        var card = new Bitmap(960, 540, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(card);
        g.Clear(Theme.Surface);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var font = new Font("Segoe UI Semibold", 22f);
        using var brush = new SolidBrush(Theme.Muted);
        using var middle = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(text, font, brush, new RectangleF(0, 0, 960, 540), middle);
        return card;
    }

    /// <summary>The account's name and password boxes of the login screen painted over: no picture that leaves shows them.</summary>
    internal static void HideAccount(Graphics g, Bitmap image, double scale)
    {
        var bits = image.LockBits(new Rectangle(Point.Empty, image.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var data = new byte[image.Width * image.Height * 4];
        try
        {
            for (int y = 0; y < image.Height; y++)
                System.Runtime.InteropServices.Marshal.Copy(bits.Scan0 + y * bits.Stride, data, y * image.Width * 4, image.Width * 4);
        }
        finally { image.UnlockBits(bits); }
        using var frame = Frame.FromArray(image.Width, image.Height, data);
        if (Vision.ScreenLogin.Fields(frame) is not { } box)
            return;
        using var brush = new SolidBrush(Color.FromArgb(24, 24, 28));
        g.FillRectangle(brush, (float)(box.X * scale), (float)(box.Y * scale), (float)(box.Width * scale), (float)(box.Height * scale));
    }

    internal static byte[] Jpeg(Bitmap image, int side)
    {
        double k = Math.Min(1d, (double)side / Math.Max(image.Width, image.Height));
        using var small = new Bitmap(Math.Max(1, (int)(image.Width * k)), Math.Max(1, (int)(image.Height * k)), PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            g.DrawImage(image, new Rectangle(Point.Empty, small.Size));
            HideAccount(g, image, k);
        }
        using var quality = new EncoderParameters(1);
        quality.Param[0] = new EncoderParameter(Encoder.Quality, 74L);
        using var to = new MemoryStream();
        small.Save(to, ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid), quality);
        return to.ToArray();
    }
}
