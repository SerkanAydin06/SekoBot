using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>
/// The market NPC's shop window ("Satıcı": its goods, "Satın Al" and "Sat" under them) as the game opens it, at its
/// usual place on the left (seen at 398–716 × 122–545 of 1558 × 1000). Known by its title plate.
/// </summary>
internal static class ScreenShop
{
    /// <summary>The title plate ("Satıcı") at a 1000 px high screen: 118 × 20 px from (496, 128), kept as 2 × 2 px blocks.</summary>
    private const int TitleLeft = 496, TitleTop = 128, TitleW = 59, TitleH = 10, Block = 2;
    private static readonly double[] Title = [57,59,127,82,87,88,91,103,101,103,100,97,100,100,101,104,100,103,103,99,100,101,99,107,105,105,107,103,102,102,104,104,105,104,104,102,102,102,106,106,104,108,102,99,101,99,102,103,101,101,102,97,86,86,89,80,77,67,36,79,66,32,38,4,6,8,7,6,6,7,7,8,7,7,6,6,7,7,6,6,12,19,20,15,10,9,7,11,18,9,7,6,8,8,8,6,7,8,10,10,10,7,7,6,6,7,7,6,6,6,7,7,6,3,59,15,66,97,79,47,21,8,13,13,12,12,12,13,14,14,16,15,14,14,13,14,15,15,14,121,166,158,54,15,16,15,29,159,18,15,14,15,16,16,15,16,15,15,14,14,14,14,14,14,15,15,13,13,12,12,12,12,11,8,29,52,50,77,13,10,13,13,13,12,14,14,16,16,15,15,14,14,14,16,15,15,16,18,159,46,24,18,57,137,106,33,199,118,84,44,105,137,76,84,42,16,15,16,17,15,16,16,17,14,14,16,14,15,13,13,14,12,12,7,11,74,27,63,9,12,12,13,14,14,15,16,16,16,17,16,16,16,16,17,15,16,17,69,160,171,58,33,46,165,46,163,37,136,70,166,39,31,136,57,16,18,17,16,18,16,16,16,15,16,17,15,15,14,14,12,12,13,6,52,44,26,84,23,11,12,14,16,14,15,16,15,15,17,16,16,17,16,16,16,16,16,19,21,85,115,133,138,195,49,159,20,136,73,154,19,18,136,57,16,20,17,16,17,17,18,16,16,16,16,15,15,14,15,13,11,12,53,94,19,46,16,11,11,14,15,16,15,15,16,17,16,17,17,16,16,16,16,16,16,19,103,158,178,78,134,151,200,45,173,128,136,64,178,148,84,136,58,18,18,20,18,16,16,18,17,16,16,17,16,14,15,16,14,12,11,9,12,42,46,21,6,14,14,13,14,13,15,17,16,16,17,15,15,15,15,16,17,16,16,23,25,25,20,20,26,25,21,24,26,27,22,25,27,23,25,20,17,15,17,18,16,16,16,15,17,18,14,15,14,13,14,14,14,11,9,23,37,25,24,48,15,15,13,12,14,14,14,15,17,15,14,16,15,16,16,17,15,16,15,16,18,16,16,15,15,16,17,16,18,18,18,16,17,16,15,15,16,16,17,18,14,16,15,16,16,17,14,14,13,13,13,16,20,40,47,28,21,35,37,31,14,13,13,17,18,18,19,20,17,19,20,24,24,22,20,20,19,20,20,20,20,21,19,19,20,22,23,22,24,22,23,22,21,19,19,21,21,20,20,20,19,20,20,21,23,21,18,16,12,13,13,23,29,19,18];

    /// <summary>The title plate this alike (correlation): the shop is open (seen: 1.0 open; other screens under 0.64).</summary>
    internal const double Alike = 0.85;

    /// <summary>Looked for this far round its usual place (the window moved a little: seen 1 px, then not known).</summary>
    private const int Reach = 12;

    /// <summary>The title's best likeness round its usual place (every pixel tried: the plate is sharp).</summary>
    public static double Likeness(Frame frame) => Best(frame).Like;

    /// <summary>The title's best place round its usual one (pixels of the screen) and how alike there.</summary>
    private static (double Like, int Dx, int Dy) Best(Frame frame)
    {
        int w = frame.Width, h = frame.Height;
        if (w < 800 || h < 500)
            return (0, 0, 0);
        double s = h / 1000.0;
        int x0 = (int)Math.Round(TitleLeft * s), y0 = (int)Math.Round(TitleTop * s), reach = (int)Math.Ceiling(Reach * s);
        // The usual place first (most often it is there).
        double first = LikenessAt(frame, x0, y0, s);
        if (first >= Alike)
            return (first, 0, 0);
        (double Like, int Dx, int Dy) best = (first, 0, 0);
        for (int dy = -reach; dy <= reach; dy++)
            for (int dx = -reach; dx <= reach; dx++)
                if ((dx != 0 || dy != 0) && LikenessAt(frame, x0 + dx, y0 + dy, s) is var like && like > best.Like)
                    best = (like, dx, dy);
        return best;
    }

    private static double LikenessAt(Frame frame, int x0, int y0, double s)
    {
        double b = Block * s;
        if (x0 < 0 || y0 < 0 || x0 + TitleW * b >= frame.Width || y0 + TitleH * b >= frame.Height)
            return 0;
        var seen = new double[TitleW * TitleH];
        for (int j = 0; j < TitleH; j++)
            for (int i = 0; i < TitleW; i++)
            {
                double sum = 0;
                int n = 0;
                for (int y = (int)(y0 + j * b); y < (int)(y0 + (j + 1) * b); y++)
                    for (int x = (int)(x0 + i * b); x < (int)(x0 + (i + 1) * b); x++)
                    {
                        int k = y * frame.Stride + x * 4;
                        sum += (frame.Data[k] + frame.Data[k + 1] + frame.Data[k + 2]) / 3.0;
                        n++;
                    }
                seen[j * TitleW + i] = n > 0 ? sum / n : 0;
            }
        double ma = Title.Average(), mb = seen.Average(), ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < seen.Length; i++)
        {
            ab += (Title[i] - ma) * (seen[i] - mb);
            aa += (Title[i] - ma) * (Title[i] - ma);
            bb += (seen[i] - mb) * (seen[i] - mb);
        }
        return aa < 1 || bb < 1 ? 0 : ab / Math.Sqrt(aa * bb);
    }

    public static bool Open(Frame frame) => Likeness(frame) >= Alike;

    /// <summary>How far the window is from its usual place (pixels of the screen).</summary>
    public static (int Dx, int Dy) Offset(Frame frame)
    {
        var (_, dx, dy) = Best(frame);
        return (dx, dy);
    }

    /// <summary>The shop's close button (its X; seen at 701, 137), moved with the window as found.</summary>
    public static Point Close(Frame frame)
    {
        double s = frame.Height / 1000.0;
        var (_, dx, dy) = Best(frame);
        return new((int)Math.Round(701 * s) + dx, (int)Math.Round(137 * s) + dy);
    }
}
