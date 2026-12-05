using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>
/// The screen covered with leaves (the character walked into a tree; the user: "ekranda çok ağaç yaprakları ile
/// kaplanıyor"): round the middle, many green pixels with sharp edges between them (the leaves; grass is green but
/// even). Seen: grass 0–2 %, leaves 7–18 %.
/// </summary>
internal static class ScreenLeaves
{
    /// <summary>This share of the middle green and sharp: leaves.</summary>
    internal const double Share = 0.06;

    public static double Measure(Frame frame)
    {
        int w = frame.Width, h = frame.Height;
        if (w < 200 || h < 150)
            return 0;
        int x0 = w / 4, x1 = w * 3 / 4, y0 = h / 5, y1 = h * 4 / 5;
        var d = frame.Data;
        int n = 0, leaf = 0;
        for (int y = y0; y < y1; y += 3)
        {
            int row = y * frame.Stride, below = (y + 1) * frame.Stride;
            for (int x = x0; x < x1; x += 3)
            {
                int i = row + x * 4;
                int b = d[i], g = d[i + 1], r = d[i + 2];
                n++;
                if (g * 100 <= r * 105 || g * 100 <= b * 110)
                    continue;
                int l = r + g + b, right = d[i + 4] + d[i + 5] + d[i + 6], down = d[below + x * 4] + d[below + x * 4 + 1] + d[below + x * 4 + 2];
                if ((Math.Abs(l - right) + Math.Abs(l - down)) / 3 > 25)
                    leaf++;
            }
        }
        return n == 0 ? 0 : (double)leaf / n;
    }

    public static bool Leafy(Frame frame) => Measure(frame) >= Share;
}
