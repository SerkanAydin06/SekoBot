namespace SekoBot.UI;

/// <summary>What the side panel shows (filled by the main window).</summary>
/// <param name="GameWindow">The game window the bot plays (0 when none): the panel is tied to it.</param>
/// <param name="HpPotions">HP and MP potions left in the bag (the ones on the potion keys), when known.</param>
internal sealed record MiniInfo(string Name, string Status, Color StatusColor, double? Hp, double? Mp, string ExpRate, string Mobs,
    bool Running, Rectangle? Game, nint GameWindow = 0, int? HpPotions = null, int? MpPotions = null, bool Attack = true, string? Market = null,
    string Exp10 = "", string Elapsed = "", IReadOnlyList<(string Name, int Picked, int Thrown, int Sold)>? Items = null, int Level = 0,
    string Place = "", double? ExpPercent = null, string ToLevel = "", string ExpLeft = "", string Exp10Average = "", EventCard? Events = null,
    IReadOnlyList<(string Caption, string Value)>? WorkChips = null, MarketBoard? Board = null, FishBoard? Fish = null);

/// <summary>Fishing for the side panel: the casts, how each wait before the pull went (all the pulls ever), the latest pulls.</summary>
/// <param name="Best">The best wait's place in <paramref name="Bins"/> (-1: not known yet).</param>
internal sealed record FishBoard(int Casts, int Caught, int Missed, IReadOnlyList<(string Name, double Rate, int Caught, int Pulls)> Bins, int Best, IReadOnlyList<string> Pulls);

