using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using SekoBot.Capture;
using Windows.Graphics.Imaging;

namespace SekoBot.Vision;

/// <summary>
/// A question of the game in the middle of the screen (the rest blurred): "… eşyasını 1,600 Yang karşılığında satmak
/// ister misin?" (selling), "Bu nesneyi gerçekten düşürmek istiyor musun?" (throwing). Read with Windows' text reader:
/// its words and where its "Evet" and "Hayır" are (the question's height changes with its lines: not a fixed place).
/// </summary>
internal static class ScreenQuestion
{
    /// <summary>Where the question may stand (of a 1000 px high screen, from the middle).</summary>
    private const int HalfWide = 300, Top = 360, Bottom = 660, Scale = 2, Margin = 8;

    internal sealed record Reading(string Text, Point? Yes, Point? No);

    public static (Piece Piece, int X0, int Y0, double S) Cut(Frame frame)
    {
        double s = frame.Height / 1000.0;
        int middle = (int)Math.Round(frame.Width / 2.0 / s);
        var box = new Rectangle(middle - HalfWide, Top, 2 * HalfWide, Bottom - Top);
        return (Text.Cut(frame, box, Scale, least: 150, m: Margin), (int)Math.Round(box.X * s), (int)Math.Round(box.Y * s), s);
    }

    public static async Task<Reading?> Read((Piece Piece, int X0, int Y0, double S) cut)
    {
        var engine = ChatText.Engine;
        if (engine == null)
            return null;
        var piece = cut.Piece;
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(piece.Data.AsBuffer(), BitmapPixelFormat.Bgra8, piece.Width, piece.Height, BitmapAlphaMode.Premultiplied);
        var result = await ChatText.Recognize(engine, bitmap);
        Point? yes = null, no = null;
        var lines = new List<string>();
        foreach (var line in result.Lines)
        {
            var words = line.Words.ToList();
            if (words.Count == 1 || words.All(w => Button(w.Text) != null))
            {
                foreach (var word in words)
                {
                    var r = word.BoundingRect;
                    var at = new Point(cut.X0 + (int)Math.Round((r.X + r.Width / 2 - Margin) / Scale),
                                       cut.Y0 + (int)Math.Round((r.Y + r.Height / 2 - Margin) / Scale));
                    switch (Button(word.Text))
                    {
                        case true: yes = at; continue;
                        case false: no = at; continue;
                    }
                }
                if (words.All(w => Button(w.Text) != null))
                    continue;
            }
            lines.Add(line.Text.Trim());
        }
        return new Reading(string.Join(" ", lines).Trim(), yes, no);
    }

    /// <summary>"Evet" (true), "Hayır" (false), else null (the reader may miss a letter).</summary>
    private static bool? Button(string word)
    {
        string w = word.Trim().ToLowerInvariant();
        return w is "evet" or "evei" or "euet" ? true : w is "hayır" or "hayir" or "hayr" or "hayi" ? false : null;
    }

    private static readonly Regex Sell = new(@"^(?<name>.+?)\s*\(\s*(?<n>\d+)\s*adet\s*\)\s*e[şs]yas[ıi1l]n[ıi1l]\s*(?<price>[\d.,]+)\s*Yang", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>A selling question: the item's name, how many, the price (null: not one).</summary>
    public static (string Name, int Count, long Price)? Selling(string text)
    {
        if (Sell.Match(text.Trim()) is not { Success: true } m)
            return null;
        long.TryParse(m.Groups["price"].Value.Replace(",", "").Replace(".", ""), out long price);
        int.TryParse(m.Groups["n"].Value, out int n);
        return (m.Groups["name"].Value.Trim(), Math.Max(1, n), price);
    }
}
