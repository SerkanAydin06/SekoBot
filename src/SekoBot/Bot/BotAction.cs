namespace SekoBot.Bot;

internal abstract record BotAction
{
    internal TaskCompletionSource<bool>? Completion { get; init; }
}

/// <summary>
/// Reading an action's <see cref="BotAction.Completion"/> from the bot's tick, which must never wait or throw.
/// <c>Task.Result</c> waits while the action is still going and throws when it ended with an error or a cancel; these
/// only look: an action that did not end well counts as not done (the same as the input refusing it).
/// </summary>
internal static class Completions
{
    /// <summary>The action has ended (well or not): its outcome can be read without waiting.</summary>
    public static bool Ended(this TaskCompletionSource<bool> completion) => completion.Task.IsCompleted;

    /// <summary>The action ended and was really sent; false while still going, refused, failed or cancelled.</summary>
    public static bool Sent(this TaskCompletionSource<bool> completion) =>
        completion.Task.IsCompletedSuccessfully && completion.Task.Result;
}

/// <summary>Left click at a point in game client pixels.</summary>
/// <param name="Slow">For UI buttons (e.g. "Burada yeniden başla"): the real cursor is put on
/// the button, hovers a moment, and the button is held down a bit, like a person clicks.</param>
/// <param name="Fast">With <paramref name="Slow"/>: the same careful click (game in front, hover first) with shorter waits — for the item menu and its question while throwing items away.</param>
/// <param name="Yield">A long job's click (the market scan): another SekoBot waiting for the mouse goes first.</param>
/// <param name="StillWanted">Asked right before the press (after waiting for the mouse): false = no click at all
/// (the window it was for has closed meanwhile; a click then would land on the ground and walk the character).</param>
internal sealed record ClickAction(Point Client, bool Slow = false, bool Fast = false, bool Yield = false, Func<bool>? StillWanted = null, bool Right = false) : BotAction
{
    public override string ToString() => $"Tıkla ({Client.X}, {Client.Y}){(Slow ? " yavaş" : "")}";
}

/// <summary>Drag with the left button held, like a person does (an item out of the bag onto the
/// ground). Points in game client pixels; the game is brought to the front for it.</summary>
internal sealed record MouseDragAction(Point From, Point To, Func<bool>? StillWanted = null, Func<Point?>? LiveDestination = null) : BotAction
{
    public override string ToString() => $"Sürükle ({From.X}, {From.Y}) → ({To.X}, {To.Y})";
}

/// <summary>Types text into the game (the box that has the focus), letter by letter; the game is
/// brought to the front for it. <paramref name="ClearFirst"/>: whatever is in the box goes first (Ctrl+A,
/// Backspace) — a movement key still on its way can land in it (seen: "sAs" for "As").</summary>
internal sealed record TypeTextAction(string Text, bool ClearFirst = false) : BotAction
{
    internal Func<bool>? StillWanted { get; init; }

    /// <summary>A password or a name never to be written anywhere.</summary>
    internal bool Hidden { get; init; }

    public override string ToString() => Hidden ? "Yaz (gizli)" : $"Yaz \"{Text}\"";
}

/// <summary>The picture now kept as an example of a game window (GÖRÜNTÜ mode, to learn the window's layout).</summary>
internal sealed record ShotAction(string Name) : BotAction;

/// <summary>The mouse put over a point of the game and left there (an item's name shows under it).</summary>
internal sealed record HoverAction(Point Client) : BotAction;

internal sealed record KeyTapAction(Keys Key) : BotAction
{
    internal Func<bool>? StillWanted { get; init; }

    /// <summary>The same key pressed once more right after (the game sometimes misses the HP potion's key): not
    /// counted as another potion drunk.</summary>
    internal bool Again { get; init; }

    public override string ToString() => $"Tuş {Key}";
}

internal sealed record KeyDownAction(Keys Key) : BotAction
{
    public override string ToString() => $"Bas {Key}";
}

internal sealed record KeyUpAction(Keys Key) : BotAction
{
    public override string ToString() => $"Bırak {Key}";
}

internal sealed record KeyHoldAction(Keys Key, int Milliseconds) : BotAction
{
    public override string ToString() => $"Basılı tut {Key} {Milliseconds} ms";
}

/// <summary>Try one candidate from the latest search frame.</summary>
internal sealed record FindTargetAction(Point Candidate) : BotAction
{
    internal Func<bool>? StillWanted { get; init; }
    public override string ToString() => $"Mob ara ({Candidate.X}, {Candidate.Y})";
}

/// <summary>A message for the log (why the bot did something); not sent to the game.</summary>
internal sealed record NoteAction(string Text) : BotAction
{
    public override string ToString() => "Not: " + Text;
}

internal sealed record StopAction(string Reason) : BotAction
{
    public override string ToString() => "Dur: " + Reason;
}

internal enum BotPhase
{
    Stopped,
    Setup,
    Searching,
    Moving,
    Fighting,
    Looting,
    Turning,
    Dead,
    Recovering,
    /// <summary>Back up after dying, the HP full: the buff skills pressed before farming on.</summary>
    Buffing,
    /// <summary>Out of the farm area: walking back to its middle.</summary>
    Returning,
    /// <summary>Touching mobs one by one so a group follows (then hit together).</summary>
    Gathering
}

internal static class BotPhaseText
{
    public static string ToTurkish(this BotPhase phase) => phase switch
    {
        BotPhase.Setup => "Kamera ayarlanıyor",
        BotPhase.Searching => "Mob arıyor",
        BotPhase.Moving => "Yürüyor",
        BotPhase.Fighting => "Saldırıyor",
        BotPhase.Looting => "Eşya toplanıyor",
        BotPhase.Turning => "Yön değiştiriyor",
        BotPhase.Dead => "Öldü, yeniden doğma bekleniyor",
        BotPhase.Recovering => "Can dolduruluyor",
        BotPhase.Buffing => "Buff basılıyor",
        BotPhase.Returning => "Farm alanına dönüyor",
        BotPhase.Gathering => "Mob topluyor",
        _ => "Durduruldu"
    };
}
