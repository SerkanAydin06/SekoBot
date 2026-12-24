namespace SekoBot.Bot;

/// <summary>
/// The hours of the week against each other (Monday first, 24 hours): how much better or worse than usual the farming went.
/// Bots of different levels earn very differently, and more as they grow: each bot's hour is held against its own usual hour of
/// that week, so it is the hour that is compared, not who happened to play in it.
/// </summary>
internal sealed class HourTable
{
    internal const int Days = 30;
    /// <summary>Farmed less than this in it (minutes): nothing is said of it.</summary>
    internal const double Least = 10;

    internal sealed class Cell
    {
        public double Farm, Earned, Usual;
        /// <summary>1: as usual; null: hardly farmed.</summary>
        public double? Ratio => Farm >= Least && Usual > 0 ? Earned / Usual : null;
        public double PerHour => Farm > 0 ? Earned / (Farm / 60) : 0;
        public void Add(Cell c) => (Farm, Earned, Usual) = (Farm + c.Farm, Earned + c.Earned, Usual + c.Usual);
    }

    public Cell[,] Cells { get; } = new Cell[7, 24];
    /// <summary>Each hour over all the days, each day over all its hours.</summary>
    public Cell[] ByHour { get; } = [.. Enumerable.Range(0, 24).Select(_ => new Cell())];
    public Cell[] ByDay { get; } = [.. Enumerable.Range(0, 7).Select(_ => new Cell())];
    public double Farm => ByDay.Sum(d => d.Farm);

    internal static int DayOf(DateTime at) => ((int)at.DayOfWeek + 6) % 7;

    public static HourTable Of(IEnumerable<Growth> bots, Func<GrowthHour, double> value, DateTime now)
    {
        var table = new HourTable();
        for (int d = 0; d < 7; d++)
            for (int h = 0; h < 24; h++)
                table.Cells[d, h] = new();
        foreach (var bot in bots)
            foreach (var week in bot.Within(now.AddDays(-Days), now).Where(h => h.Farm > 0).GroupBy(h => (int)((now - h.At).TotalDays / 7)))
            {
                // An hour with hardly a mob killed wasn't farmed (stopped, or waiting for the game): it says nothing of the hour.
                double kills = week.Sum(h => h.Kills) / week.Sum(h => h.Farm);
                var farmed = week.Where(h => h.Kills / h.Farm >= kills * 0.25).ToList();
                double farm = farmed.Sum(h => h.Farm), usual = farm > 0 ? farmed.Sum(value) / farm : 0;
                if (farm < 60 || usual <= 0)
                    continue;
                foreach (var h in farmed)
                    table.Cells[DayOf(h.At), h.At.Hour].Add(new() { Farm = h.Farm, Earned = value(h), Usual = usual * h.Farm });
            }
        for (int d = 0; d < 7; d++)
            for (int h = 0; h < 24; h++)
            {
                table.ByDay[d].Add(table.Cells[d, h]);
                table.ByHour[h].Add(table.Cells[d, h]);
            }
        return table;
    }

    /// <summary>The best and the worst hour of the day, where they were farmed on three days of the week at least.</summary>
    public (int Best, int Worst)? Ends()
    {
        var sure = Enumerable.Range(0, 24).Where(h => ByHour[h].Farm >= 180 && Enumerable.Range(0, 7).Count(d => Cells[d, h].Ratio != null) >= 3).OrderBy(h => ByHour[h].Ratio).ToList();
        return sure.Count >= 6 ? (sure[^1], sure[0]) : null;
    }
}
