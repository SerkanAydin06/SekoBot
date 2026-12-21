using SekoBot.Config;
using SekoBot.Input;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// While the market is scanned or watched, a message the user wrote is shouted in the global chat every
/// few seconds (the user 2026-12-21: "elimdeki bir şeyi satıcam, 40 saniyede bir yazsın"): Enter opens the
/// chat line, "!" + the text is typed, Enter sends it. Whether it came in the chat is read from memory;
/// not seen three times in a row: shouting stops for this scan.
/// </summary>
internal sealed partial class BotEngine
{
    internal const int ShoutSecondsLeast = 15;
    private const int ShoutMissesMost = 3;
    private DateTime _shoutAt = DateTime.MinValue;
    private int _shoutMissed, _shoutsSent, _shoutNext;
    private bool _shoutOff;

    /// <summary>The line to type: the text with the global chat's "!" in front (once).</summary>
    internal static string ShoutLine(string? text)
    {
        string t = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        t = t.TrimStart('!').Trim();
        return t.Length == 0 ? "" : "!" + t;
    }

    /// <summary>The messages to shout in turn: one a line (the user 2026-12-21: five messages, one every 120 s, in turn).</summary>
    internal static List<string> ShoutLines(string? text) =>
        [.. (text ?? "").Split('\n').Select(ShoutLine).Where(l => l.Length > 1)];

    internal static bool ShoutDue(BotProfile p, DateTime last, DateTime now) =>
        p.MarketShout && ShoutLines(p.MarketShoutText).Count > 0 &&
        now - last >= TimeSpan.FromSeconds(Math.Max(ShoutSecondsLeast, p.MarketShoutSeconds));

    /// <summary>The chat line shows our message (the game may draw it with the name in front, without the "!").</summary>
    internal static bool ShoutSeen(IEnumerable<ChatLine> lines, string line)
    {
        string Plain(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        string body = Plain(line.TrimStart('!'));
        return body.Length > 0 && lines.Any(l => Plain(l.Message).Contains(body, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A new market scan: shouting starts again (the first one at once).</summary>
    private void ResetShout()
    {
        _shoutAt = DateTime.MinValue;
        _shoutMissed = _shoutsSent = _shoutNext = 0;
        _shoutOff = false;
    }

    /// <summary>The chat lines read lately (by <see cref="SocialTick"/>), with when they came: the shout looks for itself there.</summary>
    private readonly System.Collections.Concurrent.ConcurrentQueue<(DateTime At, ChatLine Line)> _heard = new();

    private void HeardChat(IEnumerable<ChatLine> lines)
    {
        foreach (var line in lines)
            _heard.Enqueue((DateTime.Now, line));
        while (_heard.Count > 200 && _heard.TryDequeue(out _)) { }
    }

    private IEnumerable<ChatLine> HeardSince(DateTime since) => _heard.Where(h => h.At >= since).Select(h => h.Line);

    private static async Task<bool> RunAsync(InputExecutor input, BotAction action, CancellationToken token)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        input.Enqueue(action with { Completion = done });
        try { return await done.Task.WaitAsync(TimeSpan.FromSeconds(30), token); }
        catch (TimeoutException) { return false; }
    }

    /// <summary>Shouts the set message when its time came. True when something was typed (the loop looks again).</summary>
    private async Task<bool> ShoutIfDueAsync(InputExecutor input, CancellationToken token)
    {
        var p = Profile;
        if (_shoutOff || !ShoutDue(p, _shoutAt, DateTime.Now))
            return false;
        _shoutAt = DateTime.Now;
        var lines = ShoutLines(p.MarketShoutText);
        string line = lines[_shoutNext++ % lines.Count];
        var pressedAt = DateTime.Now; // only lines that come now count
        await RunAsync(input, new KeyTapAction(Keys.Enter), token);
        await Task.Delay(PressTime.Vary(600), token);
        if (!await RunAsync(input, new TypeTextAction(line, ClearFirst: true), token))
        {
            // The line may be open with part of the text in it: Esc empties and closes it.
            await RunAsync(input, new KeyTapAction(Keys.Escape), token);
            _log("📢 Global mesaj yazılamadı (oyun penceresi önde değildi ya da yazı yarıda kaldı); sonra yeniden denenecek.");
            return true;
        }
        await Task.Delay(PressTime.Vary(300), token);
        await RunAsync(input, new KeyTapAction(Keys.Enter), token);
        bool seen = false;
        for (int i = 0; i < 10 && !seen; i++)
        {
            await Task.Delay(500, token);
            seen = ShoutSeen(HeardSince(pressedAt), line);
        }
        if (seen)
        {
            _shoutMissed = 0;
            if (++_shoutsSent == 1 || _shoutsSent % 20 == 0)
                _log($"📢 Global sohbete yazıldı ({_shoutsSent}. kez, {Math.Max(ShoutSecondsLeast, p.MarketShoutSeconds)} sn'de bir): {line}");
            return true;
        }
        if (++_shoutMissed >= ShoutMissesMost)
        {
            _shoutOff = true;
            string said = $"📢 Global mesaj {ShoutMissesMost} kez üst üste sohbette görülmedi; bu taramada artık yazılmıyor. (Oyun izin vermiyor olabilir: seviye, bekleme süresi…)";
            _log(said);
            Notify(said);
        }
        else
            _log($"📢 Global mesaj yazıldı ama sohbette görülmedi ({_shoutMissed}/{ShoutMissesMost}): {line}");
        return true;
    }
}
