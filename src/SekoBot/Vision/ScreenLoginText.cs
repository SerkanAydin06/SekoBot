using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using SekoBot.Capture;
using Windows.Graphics.Imaging;

namespace SekoBot.Vision;

/// <summary>
/// What stands in the login screen's boxes: the account's name (never the password) and the channel, and the rows of the
/// channel list when it is open (the user, 2026-12-25: back on the channel it was on, the name not written again and again).
/// </summary>
internal static partial class ScreenLoginText
{
    /// <summary>A line read, and where it stands (client pixels).</summary>
    internal readonly record struct Line(string Text, Rectangle At);

    private const int Scale = 3, Rim = 12;

    /// <summary>Bright writing on a dark ground, whatever its colour, turned to dark on white.</summary>
    public static ScreenNotice.Piece? Cut(Frame frame, Rectangle at)
    {
        at.Intersect(new Rectangle(0, 0, frame.Width, frame.Height));
        if (at.Width < 10 || at.Height < 8)
            return null;
        int cw = at.Width * Scale + 2 * Rim, ch = at.Height * Scale + 2 * Rim;
        var data = new byte[cw * ch * 4];
        Array.Fill(data, (byte)255);
        for (int y = 0; y < at.Height * Scale; y++)
            for (int x = 0; x < at.Width * Scale; x++)
            {
                var (b, g, r) = frame.Pixel(at.Left + x / Scale, at.Top + y / Scale);
                int d = ((Rim + y) * cw + Rim + x) * 4;
                data[d] = data[d + 1] = data[d + 2] = (byte)(255 - Math.Max(r, Math.Max(g, b)));
            }
        return new(data, cw, ch, at.Left - Rim / Scale, at.Top - Rim / Scale, Scale);
    }

    public static async Task<List<Line>> Read(ScreenNotice.Piece piece)
    {
        if (ChatText.Engine is not { } engine)
            return [];
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(piece.Data.AsBuffer(), BitmapPixelFormat.Bgra8, piece.Width, piece.Height, BitmapAlphaMode.Premultiplied);
        var lines = new List<Line>();
        foreach (var line in (await ChatText.Recognize(engine, bitmap)).Lines)
        {
            double left = line.Words.Min(w => w.BoundingRect.Left), top = line.Words.Min(w => w.BoundingRect.Top),
                right = line.Words.Max(w => w.BoundingRect.Right), bottom = line.Words.Max(w => w.BoundingRect.Bottom);
            lines.Add(new(line.Text, Rectangle.FromLTRB(piece.X + (int)(left / piece.Scale), piece.Y + (int)(top / piece.Scale),
                piece.X + (int)(right / piece.Scale), piece.Y + (int)(bottom / piece.Scale))));
        }
        return lines;
    }

    /// <summary>A box without the picture at its left end and the arrow at its right.</summary>
    public static Rectangle Inside(Rectangle box) =>
        Rectangle.FromLTRB(box.Left + box.Width * 11 / 100, box.Top + 3, box.Right - box.Width * 10 / 100, box.Bottom - 3);

    [GeneratedRegex(@"kana[l1iı|!]\W{0,3}(\d{1,2})(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Numbered();

    /// <summary>The channel's number in "Kanal 3" (0: none written).</summary>
    public static int Channel(string text) => Numbered().Match(text) is { Success: true } m && int.Parse(m.Groups[1].Value) is var n && n > 0 ? n : 0;

    /// <summary>
    /// Where the channel stands in the open list: its own row, or a row the reader missed between two it read (evenly apart).
    /// Never outside the rows seen: under the list is "Giriş Yap".
    /// </summary>
    public static Rectangle? Row(IReadOnlyList<Line> lines, int channel, Rectangle box)
    {
        var rows = lines.Where(l => !box.IntersectsWith(l.At)).Select(l => (Channel: Channel(l.Text), l.At)).Where(l => l.Channel > 0).OrderBy(l => l.Channel).ToList();
        if (rows.Where(r => r.Channel == channel).ToList() is { Count: > 0 } own)
            return own.Count == 1 ? own[0].At : null;
        var under = rows.LastOrDefault(r => r.Channel < channel);
        var over = rows.FirstOrDefault(r => r.Channel > channel);
        if (under.Channel == 0 || over.Channel == 0)
            return null;
        double step = (double)(over.At.Top - under.At.Top) / (over.Channel - under.Channel);
        // One under the other, a line's height apart at least; the others in step too.
        if (Math.Abs(step) < under.At.Height || rows.Any(r => Math.Abs(r.At.Top - under.At.Top - (r.Channel - under.Channel) * step) > Math.Max(3, under.At.Height / 2)))
            return null;
        return under.At with { Y = under.At.Top + (int)Math.Round(step * (channel - under.Channel)) };
    }

    /// <summary>The letters the reader takes for each other made one (0/O, 1/l/I, 5/S…).</summary>
    internal static string Fold(string name) => new([.. name.Where(char.IsLetterOrDigit).Select(c => char.ToLowerInvariant(c) switch
    {
        'o' or 'ö' => '0', 'l' or 'i' or 'ı' or 'j' => '1', 's' or 'ş' => '5', 'b' => '8', 'z' => '2', 'q' or 'g' or 'ğ' => '9', 'ü' or 'v' => 'u', 'ç' => 'c', 'İ' or 'I' => '1', var o => o,
    })]);

    /// <summary>The box holds this account's name, and that can't be another of <paramref name="others"/>.</summary>
    public static bool SameName(string read, string name, IEnumerable<string> others) =>
        Fold(name) is { Length: > 2 } wanted && Fold(read) == wanted && !others.Any(o => o != name && Fold(o) == wanted);

    /// <summary>Something is written in the password's box (its dots; what, isn't looked at).</summary>
    public static bool Filled(Frame frame, Rectangle box)
    {
        var at = Inside(box);
        int seen = 0;
        for (int y = Math.Max(0, at.Top); y < at.Bottom && y < frame.Height; y++)
            for (int x = at.Left + box.Width / 25; x < at.Right && x < frame.Width; x++)
                if (frame.Pixel(x, y) is var (b, g, r) && Math.Min(r, Math.Min(g, b)) >= 150)
                    seen++;
        return seen >= 15;
    }
}
