namespace SekoBot.UI;

/// <summary>A drop event going on now: its item, the level it needs, until when, and how many of it this run took.</summary>
internal sealed record LiveEvent(string Item, int MinLevel, bool LevelOk, DateTime Start, DateTime End, int Taken);

/// <summary>A drop event to come.</summary>
internal sealed record NextEvent(string Item, int MinLevel, DateTime Start);

/// <summary>The game's drop events for the small mode's DURUM page (the user: "etkinlik bilgileri minimodda iken yazsın").</summary>
internal sealed record EventCard(IReadOnlyList<LiveEvent> Live, IReadOnlyList<NextEvent> Next)
{
    /// <summary>"42 dk", "1 sa 35 dk".</summary>
    public static string Left(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours} sa {t.Minutes} dk" : $"{Math.Max(1, (int)Math.Ceiling(t.TotalMinutes))} dk";
}
