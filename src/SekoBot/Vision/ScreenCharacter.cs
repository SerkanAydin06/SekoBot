using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using SekoBot.Capture;
using Windows.Graphics.Imaging;

namespace SekoBot.Vision;

/// <summary>What the character window (C) says: the character's name, level, EXP and the EXP still needed for the next level.</summary>
internal sealed record CharacterSheet(string Name, int Level, long Exp, long Needed);

/// <summary>
/// The character window (C) read with Windows' own text reader, at the place the game opens it (its left side some
/// 290 px from the screen's left at a 1000 px high screen): the name in the box at the top, under it "Seviye / EXP /
/// EXP gerekli." and their numbers.
/// </summary>
internal static class ScreenCharacter
{
    private static readonly Rectangle NameBox = new(368, 303, 95, 19), LevelExpBox = new(345, 363, 150, 22), NeededBox = new(495, 365, 90, 20);
    /// <summary>The reader leaves a lone digit out (seen: the level "9" read only this big, beside the EXP).</summary>
    private static readonly int[] LevelScales = [6, 5, 4, 7, 3];
    private const int Scale = 3;

    /// <summary>The pieces to read, taken on the looking thread (read on another).</summary>
    public static Piece[] Cut(Frame frame) =>
        [Text.Cut(frame, NameBox, Scale), Text.Cut(frame, NeededBox, Scale), .. LevelScales.Select(sc => Text.Cut(frame, LevelExpBox, sc))];

    public static async Task<CharacterSheet?> Read(Piece[] pieces)
    {
        if (pieces.Length < 3)
            return null;
        string name = (await Text.Read(pieces[0])).Replace(" ", "");
        long? needed = Number(await Text.Read(pieces[1]));
        if (name.Length < 2)
            return null;
        // "9 22,779": the level and the EXP apart (a space between, none inside one).
        foreach (var piece in pieces.Skip(2))
        {
            var parts = (await Text.Read(piece)).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Number).ToList();
            if (parts.Count == 2 && parts[0] is long lv && lv is >= 1 and <= 250 && parts[1] is long e)
                return new CharacterSheet(name, (int)lv, e, needed ?? 0);
        }
        return null;
    }

    /// <summary>"22,779" / "22.779" / "9" → the number (the reader may take O for 0, l for 1).</summary>
    internal static long? Number(string text)
    {
        string t = text.Replace('O', '0').Replace('o', '0').Replace('l', '1').Replace('I', '1').Replace('|', '1');
        t = Regex.Replace(t, @"[^0-9]", "");
        return t.Length is > 0 and < 16 && long.TryParse(t, out long n) ? n : null;
    }
}

/// <summary>A piece of the screen made ready for the text reader: light writing turned dark on white, made bigger.</summary>
internal readonly record struct Piece(byte[] Data, int Width, int Height);

/// <summary>Light writing on the game's dark windows read with Windows' text reader.</summary>
internal static class Text
{
    public static Piece Cut(Frame frame, Rectangle at, int scale, int least = 100, int m = 8)
    {
        double s = frame.Height / 1000.0;
        int x0 = (int)Math.Round(at.X * s), y0 = (int)Math.Round(at.Y * s);
        int w = Math.Max(1, (int)Math.Round(at.Width * s)), h = Math.Max(1, (int)Math.Round(at.Height * s));
        int cw = w * scale, ch = h * scale;
        // A margin of white round the writing (the reader reads better).
        int pw = cw + 2 * m, ph = ch + 2 * m;
        var data = new byte[pw * ph * 4];
        Array.Fill(data, (byte)255);
        var src = frame.Data;
        for (int y = 0; y < ch; y++)
        {
            int sy = Math.Min(frame.Height - 1, y0 + y / scale);
            for (int x = 0; x < cw; x++)
            {
                int sx = Math.Min(frame.Width - 1, x0 + x / scale);
                int i = sy * frame.Stride + sx * 4, d = ((y + m) * pw + x + m) * 4;
                int l = Math.Max(src[i], Math.Max(src[i + 1], src[i + 2]));
                byte v = l >= least ? (byte)Math.Max(0, 255 - l) : (byte)255;
                data[d] = data[d + 1] = data[d + 2] = v;
            }
        }
        return new Piece(data, pw, ph);
    }

    public static async Task<string> Read(Piece piece)
    {
        var engine = ChatText.Engine;
        if (engine == null)
            return "";
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(piece.Data.AsBuffer(), BitmapPixelFormat.Bgra8, piece.Width, piece.Height, BitmapAlphaMode.Premultiplied);
        var result = await engine.RecognizeAsync(bitmap);
        return string.Join(" ", result.Lines.Select(l => l.Text.Trim())).Trim();
    }
}
