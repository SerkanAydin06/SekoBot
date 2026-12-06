using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>The death window on screen: not there, there with "Burada yeniden başla" not clickable yet, or clickable.</summary>
internal enum DeathWindow { None, Waiting, Ready }

/// <summary>
/// The game's death window from the picture: two dark buttons one under the other at the top middle, "Burada yeniden
/// başla" and "Şehirde yeniden başla", in white. (The HP bar can't tell death: the game paints the whole screen red,
/// the empty part of the bar too.) Right after dying the upper button can't be clicked a while: its writing isn't
/// white then.
/// </summary>
internal static class ScreenDeath
{
    /// <summary>The buttons (of the height): half their width round the middle, the upper's and the lower's rows.</summary>
    private const double HalfWidth = 0.125, UpperTop = 0.12, UpperBottom = 0.16, LowerTop = 0.205, LowerBottom = 0.245;

    /// <summary>Where "Burada yeniden başla" is clicked.</summary>
    public static Point HereButton(int width, int height) => new(width / 2, (int)(height * (UpperTop + UpperBottom) / 2));

    /// <summary>Where "Şehirde yeniden başla" is clicked (it can be at once).</summary>
    public static Point TownButton(int width, int height) => new(width / 2, (int)(height * (LowerTop + LowerBottom) / 2));

    /// <summary>
    /// Whether the game paints the screen red as it does while the character is dead (the empty part of the HP bar
    /// then looks full). Seen: ~45–55 % of the screen clearly red when dead, at most ~7 % when playing.
    /// </summary>
    public static bool Tinted(Frame frame)
    {
        int w = frame.Width, h = frame.Height;
        if (w < 200 || h < 150)
            return false;
        int step = Math.Max(4, h / 80), n = 0, red = 0;
        var data = frame.Data;
        for (int y = 0; y < h; y += step)
        {
            int row = y * frame.Stride;
            for (int x = 0; x < w; x += step)
            {
                int i = row + x * 4;
                byte b = data[i], g = data[i + 1], r = data[i + 2];
                n++;
                if (r > g + 15 && r > b + 15)
                    red++;
            }
        }
        return red >= n * TintShare;
    }

    /// <summary>The share of the screen clearly red that is the death tint.</summary>
    internal const double TintShare = 0.35;

    public static DeathWindow Read(Frame frame)
    {
        int w = frame.Width, h = frame.Height;
        if (w < 200 || h < 150)
            return DeathWindow.None;
        int x0 = w / 2 - (int)(h * HalfWidth), x1 = w / 2 + (int)(h * HalfWidth);
        var upper = Look(frame, x0, x1, (int)(h * UpperTop), (int)(h * UpperBottom));
        var lower = Look(frame, x0, x1, (int)(h * LowerTop), (int)(h * LowerBottom));
        // Both dark buttons, the lower one's writing white (seen: ~5 % of it white, its mean light ~29).
        if (upper.Light > 45 || lower.Light > 45 || lower.White < lower.Area * 0.02)
            return DeathWindow.None;
        return upper.White >= lower.White * 0.6 ? DeathWindow.Ready : DeathWindow.Waiting;
    }

    private static (double Light, int White, int Area) Look(Frame frame, int x0, int x1, int y0, int y1)
    {
        var data = frame.Data;
        long sum = 0;
        int white = 0, n = 0;
        for (int y = y0; y < y1; y++)
        {
            int row = y * frame.Stride;
            for (int x = x0; x < x1; x++)
            {
                int i = row + x * 4;
                byte b = data[i], g = data[i + 1], r = data[i + 2];
                sum += (r + g + b) / 3;
                if (r >= 200 && g >= 200 && b >= 200)
                    white++;
                n++;
            }
        }
        return (n == 0 ? 255 : (double)sum / n, white, n);
    }
}
