using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace SekoBot.UI;

/// <summary>Several bots' screens in one picture ("/ekran hepsi" on Telegram): two side by side, each under its name.</summary>
internal static class ScreenGrid
{
    private const int Wide = 960, Gap = 10, Head = 44;

    /// <returns>Null: none of them could be read.</returns>
    public static byte[]? Make(IReadOnlyList<(string Name, string Note, byte[] Picture)> screens)
    {
        var read = new List<(string Name, string Note, Bitmap Picture)>();
        try
        {
            foreach (var (name, note, bytes) in screens)
                try
                {
                    using var stream = new MemoryStream(bytes);
                    using var picture = Image.FromStream(stream);
                    read.Add((name, note, new Bitmap(picture)));
                }
                catch (ArgumentException) { }
            if (read.Count == 0)
                return null;
            int across = read.Count == 1 ? 1 : 2, down = (read.Count + across - 1) / across;
            int high = read.Max(r => Wide * r.Picture.Height / Math.Max(1, r.Picture.Width));
            using var all = new Bitmap(across * (Wide + Gap) + Gap, down * (Head + high + Gap) + Gap, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(all))
            {
                g.Clear(Color.FromArgb(12, 15, 21));
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                using var bold = new Font("Segoe UI", 24, FontStyle.Bold, GraphicsUnit.Pixel);
                using var plain = new Font("Segoe UI", 19, FontStyle.Regular, GraphicsUnit.Pixel);
                using var bright = new SolidBrush(Color.FromArgb(240, 243, 248));
                using var muted = new SolidBrush(Color.FromArgb(150, 160, 176));
                using var line = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center };
                for (int i = 0; i < read.Count; i++)
                {
                    var (name, note, picture) = read[i];
                    int x = Gap + i % across * (Wide + Gap), y = Gap + i / across * (Head + high + Gap), h = Wide * picture.Height / Math.Max(1, picture.Width);
                    float w = g.MeasureString(name, bold).Width;
                    g.DrawString(name, bold, bright, new RectangleF(x + 4, y, w + 10, Head - 4), line);
                    // The font has no little pictures ("🛒").
                    note = string.Concat(note.Where(c => !char.IsSurrogate(c) && c != '\uFE0F')).Replace("·  ", "· ");
                    g.DrawString(note, plain, muted, new RectangleF(x + w + 14, y + 2, Math.Max(10, Wide - w - 20), Head - 4), line);
                    g.DrawImage(picture, new Rectangle(x, y + Head, Wide, h));
                }
            }
            using var to = new MemoryStream();
            using var quality = new EncoderParameters(1) { Param = [new EncoderParameter(Encoder.Quality, 82L)] };
            all.Save(to, ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid), quality);
            return to.ToArray();
        }
        finally
        {
            foreach (var r in read)
                r.Picture.Dispose();
        }
    }
}
