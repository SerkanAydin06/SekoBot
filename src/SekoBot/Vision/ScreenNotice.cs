using System.Runtime.InteropServices.WindowsRuntime;
using SekoBot.Capture;
using Windows.Graphics.Imaging;

namespace SekoBot.Vision;

/// <summary>
/// The game's own warning about unfair trades ("Karşılıksız, değeri denk olmayan ticaret…"), in the middle of the screen
/// over everything (seen 2026-12-19 while items were thrown away: the bag behind it blurred, no click got through; the bot
/// hung there until the user clicked). It has one button, "Tamam". Known by its writing: the text and the button both have
/// to be read, so nothing else is ever clicked.
/// </summary>
internal static class ScreenNotice
{
    private const double Left = 0.30, Right = 0.70, Top = 0.28, Bottom = 0.75;

    internal readonly record struct Piece(byte[] Data, int Width, int Height, int X, int Y, int Scale);

    /// <summary>The middle of the screen, dark writing on white (taken on the looking thread, read on another).</summary>
    public static Piece? Cut(Frame frame)
    {
        int w = frame.Width, h = frame.Height;
        if (w < 200 || h < 150)
            return null;
        int x0 = (int)(w * Left), x1 = (int)(w * Right), y0 = (int)(h * Top), y1 = (int)(h * Bottom);
        int scale = h < 1300 ? 2 : 1, cw = (x1 - x0) * scale, ch = (y1 - y0) * scale;
        var data = new byte[cw * ch * 4];
        var src = frame.Data;
        for (int y = 0; y < ch; y++)
        {
            int row = (y0 + y / scale) * frame.Stride;
            for (int x = 0; x < cw; x++)
            {
                int s = row + (x0 + x / scale) * 4, d = (y * cw + x) * 4;
                byte v = (byte)(255 - (src[s] + src[s + 1] + src[s + 2]) / 3);
                data[d] = data[d + 1] = data[d + 2] = v;
                data[d + 3] = 255;
            }
        }
        return new Piece(data, cw, ch, x0, y0, scale);
    }

    /// <summary>The middle of the warning's "Tamam" (client pixels); null when the warning isn't there.</summary>
    public static async Task<Point?> Read(Piece piece)
    {
        if (ChatText.Engine is not { } engine)
            return null;
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(piece.Data.AsBuffer(), BitmapPixelFormat.Bgra8, piece.Width, piece.Height, BitmapAlphaMode.Premultiplied);
        var result = await ChatText.Recognize(engine, bitmap);
        var lines = result.Lines.Select(l => (l.Text, Word: l.Words[0].BoundingRect, Count: l.Words.Count,
            Middle: (l.Words[0].BoundingRect.Left + l.Words[^1].BoundingRect.Right) / 2)).OrderBy(l => l.Word.Y).ToList();
        // The text first, then its button: the lowest line, a word like "Tamam", right under the middle of the text.
        int last = lines.FindLastIndex(l => l.Count == 1 && IsOk(l.Text));
        if (last < 3 || !IsWarning(string.Join(" ", lines.Take(last).Select(l => l.Text))))
            return null;
        double middle = lines.Take(last).Select(l => l.Middle).Order().ElementAt(last / 2);
        if (Math.Abs(lines[last].Middle - middle) > piece.Width * 0.05)
            return null;
        var at = lines[last].Word;
        return new Point(piece.X + (int)(at.X + at.Width / 2) / piece.Scale, piece.Y + (int)(at.Y + at.Height / 2) / piece.Scale);
    }

    /// <summary>"Tamam", a letter or two misread ("Tüvtam" from a small picture).</summary>
    internal static bool IsOk(string line) => Plain(line) is { Length: >= 4 and <= 6 } word && word[0] == 't' && word.EndsWith("am");

    /// <summary>The trade warning's text: "ticaret" and at least two more of its words (a letter or two may be misread).</summary>
    internal static bool IsWarning(string text)
    {
        string plain = Plain(text);
        return plain.Contains("ticaret") && new[] { "denk", "denetlen", "engellen", "hesap", "transfer", "guvenli" }.Count(plain.Contains) >= 2;
    }

    internal static string Plain(string text) => new([.. text.ToLower(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"))
        .Select(c => c switch { 'ı' => 'i', 'ş' => 's', 'ğ' => 'g', 'ü' => 'u', 'ö' => 'o', 'ç' => 'c', _ => c }).Where(char.IsLetterOrDigit)]);
}
