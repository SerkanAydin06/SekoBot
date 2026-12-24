namespace SekoBot.Config
{
    /// <summary>How many mobs a character gathers at one place (metres on its map), learned there.</summary>
    /// <param name="Hard">The number it went wrong with (0: none yet): come back to slowly.</param>
    internal sealed record PullPlace(string Map, int X, int Y, int Cap, int Hard);
}

namespace SekoBot.Bot
{

/// <summary>Where a bot farms (metres on its map) and the mobs there.</summary>
internal sealed record PlaceNote(string Map, int X, int Y, string Mobs = "");

/// <summary>What one character earned at one place in one day.</summary>
internal sealed class PlaceDay
{
    public DateTime Day { get; set; }
    public string Map { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    public string Mobs { get; set; } = "";
    public double Farm { get; set; }
    public int Kills { get; set; }
    public long Exp { get; set; }
    public long Yang { get; set; }
    public int Deaths { get; set; }
    /// <summary>Potions drunk, and the minutes they were counted in.</summary>
    public int Potions { get; set; }
    public double PotionMinutes { get; set; }
    public int Level { get; set; }
}

/// <summary>The places farmed at, side by side (the user 2026-12-24: which one gives how much an hour): the days of every
/// character put together by place. Trips to the shop count in: they are part of what the place brings.</summary>
internal static class FarmPlaces
{
    /// <summary>Spots this near each other (metres) are one place: the area's middle is set anew now and then.</summary>
    internal const double Near = 25;
    /// <summary>Under this many minutes an hour's worth can't be told.</summary>
    internal const double SureMinutes = 30;

    internal sealed record Share(string Name, int Level, double Farm, int Kills, long Exp, long Yang, int Deaths, int Potions, double PotionMinutes)
    {
        private double? Hour(double what) => Farm >= SureMinutes ? what / (Farm / 60) : null;
        public double? ExpHour => Hour(Exp);
        public double? KillHour => Hour(Kills);
        public double? YangHour => Hour(Yang);
        public double? PotionHour => PotionMinutes >= SureMinutes ? Potions / (PotionMinutes / 60) : null;
    }

    internal sealed record Place(string Map, int X, int Y, string Mobs, Share All, List<Share> Who);

    internal static bool Same(string map, int x, int y, string otherMap, int otherX, int otherY) =>
        map == otherMap && Math.Sqrt(Math.Pow(x - otherX, 2) + Math.Pow(y - otherY, 2)) <= Near;

    /// <summary>What was earned since the last look, put to the place the bot is at.</summary>
    internal static void Add(List<PlaceDay> days, PlaceNote at, DateTime now, double minutes, int kills, long exp, long yang, int deaths, int? potions, int level)
    {
        if (at.Map.Length == 0 || minutes <= 0 && kills <= 0 && exp <= 0 && deaths <= 0)
            return;
        var day = days.LastOrDefault(d => d.Day == now.Date && Same(d.Map, d.X, d.Y, at.Map, at.X, at.Y));
        if (day == null)
            days.Add(day = new PlaceDay { Day = now.Date, Map = at.Map, X = at.X, Y = at.Y });
        if (at.Mobs.Length > 0)
            day.Mobs = at.Mobs;
        day.Farm += Math.Max(0, minutes);
        day.Kills += Math.Max(0, kills);
        day.Exp += Math.Max(0, exp);
        day.Yang += Math.Max(0, yang);
        day.Deaths += Math.Max(0, deaths);
        if (potions is int drunk)
        {
            day.Potions += Math.Max(0, drunk);
            day.PotionMinutes += Math.Max(0, minutes);
        }
        if (level > 0)
            day.Level = level;
    }

    /// <summary>The places of the days from <paramref name="from"/> on, the one farmed at longest first.</summary>
    internal static List<Place> Of(IEnumerable<(string Name, List<PlaceDay> Days)> all, DateTime from)
    {
        var groups = new List<List<(string Name, PlaceDay Day)>>();
        foreach (var one in all.SelectMany(a => a.Days.Where(d => d.Day >= from).Select(d => (a.Name, Day: d))).OrderByDescending(d => d.Day.Farm))
            if (groups.Find(g => Same(g[0].Day.Map, g[0].Day.X, g[0].Day.Y, one.Day.Map, one.Day.X, one.Day.Y)) is { } group)
                group.Add(one);
            else
                groups.Add([one]);
        return [.. groups.Select(g => new Place(g[0].Day.Map, g[0].Day.X, g[0].Day.Y,
                g.OrderByDescending(d => d.Day.Day).Select(d => d.Day.Mobs).FirstOrDefault(m => m.Length > 0) ?? "", SumOf("", g.Select(d => d.Day)),
                [.. g.GroupBy(d => d.Name).Select(w => SumOf(w.Key, w.Select(d => d.Day))).OrderByDescending(w => w.Farm)]))
            .OrderByDescending(p => p.All.Farm)];
    }

    private static Share SumOf(string name, IEnumerable<PlaceDay> days)
    {
        var d = days.ToList();
        return new(name, d.Max(x => x.Level), d.Sum(x => x.Farm), d.Sum(x => x.Kills), d.Sum(x => x.Exp), d.Sum(x => x.Yang), d.Sum(x => x.Deaths), d.Sum(x => x.Potions), d.Sum(x => x.PotionMinutes));
    }

    /// <summary>The two kinds of mobs there are most of ("Kaplan, Aç Ayı").</summary>
    internal static string Most(IEnumerable<string> names) =>
        string.Join(", ", names.Where(n => n.Length > 0).GroupBy(n => n).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Take(2).Select(g => g.Key));
}
}
