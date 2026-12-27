namespace SekoBot.Input;

/// <summary>The last keys and clicks sent to the game (every part of the bot), to tell what went before something odd
/// (the merchant's window closing by itself in the middle of a sale). Key names only, never typed text.</summary>
internal static class LastInputs
{
    private const int Keep = 24;
    private static readonly Queue<(DateTime At, string What)> Sent = new();

    public static void Note(string what, DateTime? at = null)
    {
        lock (Sent)
        {
            Sent.Enqueue((at ?? DateTime.UtcNow, what));
            while (Sent.Count > Keep)
                Sent.Dequeue();
        }
    }

    /// <summary>What was sent within <paramref name="within"/>, oldest first: "Enter 0,8 sn, sağ tık 640,410 0,3 sn"; "" when nothing.</summary>
    public static string Tell(TimeSpan within, DateTime? now = null)
    {
        var until = now ?? DateTime.UtcNow;
        lock (Sent)
            return string.Join(", ", Sent.Where(s => until - s.At <= within && s.At <= until).Select(s => $"{s.What} {(until - s.At).TotalSeconds:0.0} sn"));
    }
}
