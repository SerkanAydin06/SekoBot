using System.Runtime.InteropServices.WindowsRuntime;
using SekoBot.Capture;
using Windows.Graphics.Imaging;

namespace SekoBot.Vision;

/// <summary>
/// What the game says on its login screen after "Giriş Yap", in orange between the password and the server ("Sunucu henüz
/// açılmadı.", "Bu hesap engellendi."). 2026-12-25: three accounts were closed, and the bot pressed on every three minutes
/// telling nobody.
/// </summary>
internal static class ScreenLoginSays
{
    /// <summary>The orange writing alone, black on white; null: no login screen, or nothing said.</summary>
    public static ScreenNotice.Piece? Cut(Frame frame)
    {
        if (ScreenLogin.Fields(frame) is not { } fields)
            return null;
        // The fields end halfway between the first box and the last; the writing stands a little under that.
        int y0 = Math.Max(0, fields.Bottom - fields.Height / 5), y1 = Math.Min(frame.Height, fields.Bottom + fields.Height / 2), w = fields.Width, seen = 0;
        const int Scale = 3, Rim = 12;
        int cw = w * Scale + 2 * Rim, ch = (y1 - y0) * Scale + 2 * Rim;
        var data = new byte[cw * ch * 4];
        Array.Fill(data, (byte)255);
        for (int y = y0; y < y1; y++)
            for (int x = fields.Left; x < fields.Right && x < frame.Width; x++)
            {
                var (b, g, r) = frame.Pixel(x, y);
                int orange = Math.Min(r - g - 25, r - b - 60); // the boxes' gold is far less red
                if (r < 90 || orange <= 0)
                    continue;
                seen++;
                byte v = (byte)Math.Max(0, 255 - orange * 4);
                for (int dy = 0; dy < Scale; dy++)
                    for (int dx = 0; dx < Scale; dx++)
                    {
                        int d = ((Rim + (y - y0) * Scale + dy) * cw + Rim + (x - fields.Left) * Scale + dx) * 4;
                        data[d] = data[d + 1] = data[d + 2] = v;
                    }
            }
        return seen < 60 ? null : new(data, cw, ch, fields.Left, y0, Scale);
    }

    public static async Task<string> Read(ScreenNotice.Piece piece)
    {
        if (ChatText.Engine is not { } engine)
            return "";
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(piece.Data.AsBuffer(), BitmapPixelFormat.Bgra8, piece.Width, piece.Height, BitmapAlphaMode.Premultiplied);
        return string.Join(" ", (await ChatText.Recognize(engine, bitmap)).Lines.Select(l => l.Text));
    }

    /// <summary>The name or the password isn't right: not tried again and again with it.</summary>
    internal static bool Wrong(string text)
    {
        string plain = ScreenNotice.Plain(text);
        return !Closed(text) && new[] { "hesap", "sifre", "kullanici", "bilgi" }.Any(w => plain.Contains(w, StringComparison.Ordinal))
            && new[] { "hatali", "yanlis", "gecersiz", "bulunamadi", "eslesm" }.Any(w => plain.Contains(w, StringComparison.Ordinal));
    }

    /// <summary>"Bu hesap engellendi." (or "yasaklandı"): the account is closed, trying again is no use.</summary>
    internal static bool Closed(string text)
    {
        string plain = ScreenNotice.Plain(text);
        return plain.Contains("hesa", StringComparison.Ordinal) && new[] { "engellen", "ngellendi", "yasaklan", "banlan" }.Any(w => plain.Contains(w, StringComparison.Ordinal));
    }
}
