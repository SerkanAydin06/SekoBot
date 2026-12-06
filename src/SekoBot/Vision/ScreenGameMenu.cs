using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>
/// The game's Esc menu ("Nesne Market", "Oyun Seçenekleri", … "Çıkış", "Oyun Sonu", "iptal"): a tall black panel in the
/// middle over the blurred screen. Seen opened by a stray Esc of the bot: the M map behind it not found, the menu taken
/// for the death window. Known by the panel's dark strips (its top, the gap under "Çıkış", its bottom: ~10 of light;
/// every other screen seen at least ~21 in one of them) and "iptal" written white near its bottom.
/// </summary>
internal static class ScreenGameMenu
{
    private const double Dark = 20, WhiteShare = 0.01;

    public static bool Open(Frame frame)
    {
        int w = frame.Width, h = frame.Height;
        if (w < 600 || h < 500)
            return false;
        double s = h / 1000.0;
        int x0 = (int)(w / 2.0 - 150 * s), x1 = (int)(w / 2.0 + 150 * s);
        (double Light, double White) Strip(double top, double bottom)
        {
            long sum = 0;
            int n = 0, white = 0;
            for (int y = (int)(top * h); y < (int)(bottom * h); y++)
            {
                int row = y * frame.Stride;
                for (int x = x0; x < x1; x += 2)
                {
                    int i = row + x * 4;
                    byte b = frame.Data[i], g = frame.Data[i + 1], r = frame.Data[i + 2];
                    sum += (r + g + b) / 3;
                    if (r > 200 && g > 200 && b > 200)
                        white++;
                    n++;
                }
            }
            return n == 0 ? (255, 0) : ((double)sum / n, (double)white / n);
        }
        return Strip(0.03, 0.055).Light < Dark && Strip(0.44, 0.48).Light < Dark && Strip(0.90, 0.915).Light < Dark
               && Strip(0.835, 0.865).White >= WhiteShare;
    }
}
