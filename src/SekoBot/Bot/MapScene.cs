namespace SekoBot.Bot;

/// <summary>
/// What the live map draws, from wherever the bot knows it (world units, 1 m = 100): the memory (BELLEK) or the screen
/// alone (GÖRÜNTÜ: the M map, the little map and the mobs on screen; no memory read).
/// </summary>
/// <param name="Map">The map's name ("": not known; no ground, no shops).</param>
/// <param name="Yaw">Which way the camera looks (degrees, 0 east, 90 south); null: not known yet.</param>
/// <param name="Caught">Spots the bot got caught in (trees, rocks): kept away from (GÖRÜNTÜ).</param>
/// <param name="Screen">From the screen: the legend tells what the screen can show.</param>
/// <param name="Saved">A saved map looked at while the bot doesn't play (no character on it): picked by hand, its
/// obstacles edited.</param>
internal sealed record MapScene(string Map, string Head, string Sub, double X, double Y, double? Yaw,
    IReadOnlyList<MapScene.Mob> Mobs, IReadOnlyList<(double X, double Y)> Drops, IReadOnlyList<MapScene.Player> Players,
    IReadOnlyList<(double X, double Y)>? Way, (double X, double Y, double Metres)? Farm,
    IReadOnlyList<(double X, double Y, double Metres)> Caught, string Counts, bool Screen = false, bool Saved = false)
{
    /// <summary>The user's obstacles with their shapes (circles, lines, boxes); null: <see cref="Caught"/>'s circles drawn.</summary>
    public IReadOnlyList<VisionObstacles.Spot>? Shapes { get; init; }

    /// <summary>The way the bot would take to the seller from where it is (shown when not on a trip): from, corners, where it came from.</summary>
    public ((double X, double Y) From, IReadOnlyList<(double X, double Y)> Corners, string Source)? Planned { get; init; }

    /// <summary>BELLEK: the mobs of the whole map the game doesn't draw now.</summary>
    public IReadOnlyList<Mob> Far { get; init; } = [];

    /// <summary>BELLEK: places the bot learned to keep away from (world units).</summary>
    public IReadOnlyList<(double X, double Y, double Radius)> Learned { get; init; } = [];

    internal readonly record struct Mob(double X, double Y, bool Hits = false, bool Metin = false, bool Target = false)
    {
        public string Name { get; init; } = "";
    }
    /// <param name="Why">Why it is dangerous ("" not): "başka ırk", "saldırı modunda", "seni hedef aldı".</param>
    internal readonly record struct Player(double X, double Y, string Name, bool Enemy, bool Gm,
        int Level = 0, string Class = "", string Guild = "", int Empire = 0, string Why = "");
}
