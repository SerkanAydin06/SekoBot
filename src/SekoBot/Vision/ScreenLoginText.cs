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

    /// <summary>The sizes the channel's box is read at, one after the other.</summary>
    internal static readonly int[] BoxScales = [Scale, 2, 4];

    /// <summary>Bright writing on a dark ground, whatever its colour, turned to dark on white.</summary>
    public static ScreenNotice.Piece? Cut(Frame frame, Rectangle at, int scale = Scale)
    {
        at.Intersect(new Rectangle(0, 0, frame.Width, frame.Height));
        if (at.Width < 10 || at.Height < 8)
            return null;
        int cw = at.Width * scale + 2 * Rim, ch = at.Height * scale + 2 * Rim;
        var data = new byte[cw * ch * 4];
        Array.Fill(data, (byte)255);
        for (int y = 0; y < at.Height * scale; y++)
            for (int x = 0; x < at.Width * scale; x++)
            {
                var (b, g, r) = frame.Pixel(at.Left + x / scale, at.Top + y / scale);
                int d = ((Rim + y) * cw + Rim + x) * 4;
                data[d] = data[d + 1] = data[d + 2] = (byte)(255 - Math.Max(r, Math.Max(g, b)));
            }
        return new(data, cw, ch, at.Left - Rim / scale, at.Top - Rim / scale, scale);
    }

    public static async Task<List<Line>> Read(ScreenNotice.Piece piece)
    {
        if (ChatText.Engine is not { } engine)
            return [];
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(piece.Data.AsBuffer(), BitmapPixelFormat.Bgra8, piece.Width, piece.Height, BitmapAlphaMode.Premultiplied);
        var lines = new List<Line>();
        foreach (var words in (await ChatText.Recognize(engine, bitmap)).Lines.SelectMany(l => Cells(l.Words, w => w.Text)))
        {
            double left = words.Min(w => w.BoundingRect.Left), top = words.Min(w => w.BoundingRect.Top),
                right = words.Max(w => w.BoundingRect.Right), bottom = words.Max(w => w.BoundingRect.Bottom);
            lines.Add(new(string.Join(' ', words.Select(w => w.Text)), Rectangle.FromLTRB(piece.X + (int)(left / piece.Scale), piece.Y + (int)(top / piece.Scale),
                piece.X + (int)(right / piece.Scale), piece.Y + (int)(bottom / piece.Scale))));
        }
        return lines;
    }

    /// <summary>The channels stand side by side too: a line read is parted where the next "Kanal" begins.</summary>
    internal static List<List<T>> Cells<T>(IEnumerable<T> words, Func<T, string> text)
    {
        var cells = new List<List<T>>();
        foreach (var w in words)
            if (cells.Count == 0 || text(w).StartsWith("kana", StringComparison.OrdinalIgnoreCase))
                cells.Add([w]);
            else
                cells[^1].Add(w);
        return cells;
    }

    /// <summary>
    /// Where the channels' window opens: in the middle of the picture, over the boxes, the rest blurred (seen 2026-12-26;
    /// its right edge stood at the boxes' left one).
    /// </summary>
    public static Rectangle Middle(int width, int height, Rectangle box)
    {
        int right = Math.Min(width, box.Left + box.Width / 4);
        return Rectangle.FromLTRB(Math.Max(0, width - right), height / 10, right, height * 9 / 10);
    }

    /// <summary>A box without the picture at its left end and the arrow at its right.</summary>
    public static Rectangle Inside(Rectangle box) =>
        Rectangle.FromLTRB(box.Left + box.Width * 11 / 100, box.Top + 3, box.Right - box.Width * 10 / 100, box.Bottom - 3);

    [GeneratedRegex(@"kana[l1iı|!]\W{0,3}(\d{1,2})(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Numbered();

    /// <summary>The channel's number in "Kanal 3" (0: none written).</summary>
    public static int Channel(string text) => Numbered().Match(text) is { Success: true } m && int.Parse(m.Groups[1].Value) is var n && n > 0 ? n : 0;

    /// <summary>
    /// Where the channel stands among those read (the box itself isn't one). They stand in rows and columns: one that wasn't
    /// read isn't guessed from its neighbours.
    /// </summary>
    public static Rectangle? Row(IReadOnlyList<Line> lines, int channel, Rectangle box) =>
        lines.Where(l => !box.IntersectsWith(l.At) && Channel(l.Text) == channel).Select(l => l.At).ToList() is { Count: 1 } own ? own[0] : null;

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
