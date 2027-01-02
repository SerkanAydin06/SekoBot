using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>
/// What the computer missed while its PARDUS was closed. The lines waiting for it are kept in memory only: gone with an update
/// of this PARDUS, and no more than <see cref="MostWaiting"/> (2027-01-02: 104 minutes of SekoLast's log never came). This
/// machine's own log file has them all, so at each new line to the computer they are sent out of it.
/// </summary>
internal static partial class AllLogs
{
    /// <summary>No further back than this, and no more letters.</summary>
    internal static readonly TimeSpan GapMost = TimeSpan.FromHours(24);
    private const int GapLetters = 3_000_000;

    /// <summary>True: asked and, where something was missing, sent. False: not in the game yet, whose log isn't known.</summary>
    private static bool FillGap(AllLogsNet.Line line)
    {
        string name;
        lock (Gate)
            name = _name;
        if (name.Length == 0)
            return false;
        if (line.LastThere(name) is not { } last)
            return true;
        string old = Path.Combine(ProfileStore.Directory, Instance.FileName("gunluk-eski", "txt"));
        var missed = Missed([.. Lines(old), .. Lines(LogFile.FilePath)], last, name, DateTime.Now);
        for (int at = 0; at < missed.Count;)
        {
            var part = new List<string>();
            for (int letters = 0; at < missed.Count && (part.Count == 0 || letters + missed[at].Length <= MostLetters); at++)
            {
                part.Add(missed[at]);
                letters += missed[at].Length;
            }
            line.Send(new BotNews(name, [.. part], null, Shows: true));
        }
        // Sent now: not once more out of the queue. What was logged meanwhile stays there.
        lock (Gate)
        {
            var left = StillWaiting(Waiting, missed, last);
            Waiting.Clear();
            left.ForEach(Waiting.Enqueue);
        }
        return true;
    }

    private static List<string> Lines(string path)
    {
        if (!File.Exists(path))
            return [];
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(file);
        return [.. reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0)];
    }

    /// <summary>
    /// The lines of this machine's log after <paramref name="last"/>, the computer's last one. Not those of another character
    /// played here in between: they would stand in this one's log.
    /// </summary>
    internal static List<string> Missed(List<string> log, string last, string name, DateTime now)
    {
        last = last.TrimEnd('\r', '\n');
        if (!MachineNotes.Dated(last))
            return [];
        int from = log.LastIndexOf(last) + 1;
        if (from == 0)
            from = log.FindIndex(l => MachineNotes.Dated(l) && string.CompareOrdinal(l, 0, last, 0, 21) > 0);
        if (from < 0)
            return [];
        string earliest = now.Subtract(GapMost).ToString("yyyy-MM-dd [HH:mm:ss]", System.Globalization.CultureInfo.InvariantCulture);
        int other = log.FindLastIndex(l => l.Contains(PlaysWith, StringComparison.Ordinal) && !l.Contains($"👤 {name}: ", StringComparison.Ordinal));
        // Another's turn in between: this one's begins again where it says so.
        if (other >= from && (from = log.FindIndex(other, l => l.Contains($"👤 {name}: ", StringComparison.Ordinal))) < 0)
            return [];
        var lines = log.Skip(from).SkipWhile(l => !MachineNotes.Dated(l) || string.CompareOrdinal(l, 0, earliest, 0, 21) < 0).ToList();
        int letters = 0, keep = lines.Count;
        while (keep > 0 && (letters += lines[keep - 1].Length) <= GapLetters)
            keep--;
        return [.. lines.Skip(keep).Select(l => l + Environment.NewLine)];
    }

    /// <summary>In the line telling whose game it is ("👤 Ali: "Profil1" profiliyle oynuyor").</summary>
    internal const string PlaysWith = "profiliyle oynuyor";

    /// <summary>Of the waiting lines those the computer hasn't: neither sent just now nor older than its last one.</summary>
    internal static List<string> StillWaiting(IEnumerable<string> waiting, IEnumerable<string> sent, string last)
    {
        var there = sent.Append(last).Select(l => l.TrimEnd('\r', '\n')).ToHashSet(StringComparer.Ordinal);
        return [.. waiting.Where(l => !there.Contains(l.TrimEnd('\r', '\n')) && !(MachineNotes.Dated(l) && string.CompareOrdinal(l, 0, last, 0, 21) < 0))];
    }
}
