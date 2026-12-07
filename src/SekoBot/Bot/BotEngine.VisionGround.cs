using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Memory;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: the names of the items on the ground read and told in the log, what the bot would do with each once
/// picked up (the user: "itemler yerde iken ne olduğunu anlayamıyoruz dimi … yapalım bakalım"). Only told: what is
/// picked up is not changed by it yet (first seen whether the names are read right).
/// </summary>
internal sealed partial class BotEngine
{
    /// <summary>The ground's names being read (at most a few a time, on another thread).</summary>
    private Task<List<string>>? _groundReading;
    private TimeSpan _groundReadAt = TimeSpan.FromDays(-1), _groundCountFrom = TimeSpan.FromDays(-1);
    /// <summary>When each name was told last (the same item lies there a while: told once).</summary>
    private readonly Dictionary<string, TimeSpan> _groundTold = [];
    private int _groundKnown, _groundUnknown;
    private static readonly TimeSpan GroundEvery = TimeSpan.FromSeconds(1.5), GroundToldAgain = TimeSpan.FromSeconds(45),
        GroundCountEvery = TimeSpan.FromMinutes(10);
    private const int GroundMost = 6;

    /// <summary>
    /// What a ground name read is: yang, an item of the saved item data (its upgrade unsure when only the name without it
    /// matched: "+?"), or null (not read, or no item: the game's own writing taken for a name).
    /// </summary>
    internal static (string Name, ItemInfo? Info, bool Sure)? GroundItem(string read)
    {
        string t = ScreenGroundNames.Tidy(read);
        if (t.Length < 3)
            return null;
        // "Yang", two labels side by side read as one ("Yang Yang"), the amount sometimes with it.
        if (SekoBot.Bot.VisionItems.Plain(t) is "yang" or "yana")
            return ("Yang", null, true);
        var words = t.Split([' ', '/', '|'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(w => SekoBot.Bot.VisionItems.Plain(w) == "yang") && words.All(w => SekoBot.Bot.VisionItems.Plain(w) == "yang" || w.All(c => char.IsDigit(c) || c is '.' or ',')))
            return ("Yang", null, true);
        if (SekoBot.Bot.VisionItems.Find(t) is { } info)
            return (info.Name, info, true);
        // The upgrade read wrong: the item by its name alone.
        int plus = t.LastIndexOf('+');
        if (plus > 2 && SekoBot.Bot.VisionItems.Find(t[..plus].Trim() + "+0") is { } any)
            return (VisionIconBook.Base(any.Name) + "+?", any, false);
        return null;
    }

    /// <summary>The names of the items on the screen read now and then; each new one told with what would be done with it.</summary>
    private void ReadGround(Frame frame, List<ScreenItem> items, TimeSpan now, BotProfile profile)
    {
        if (_groundReading is { IsCompleted: true } done)
        {
            _groundReading = null;
            if (done.IsCompletedSuccessfully)
                foreach (string read in done.Result)
                    TellGround(read, now, profile);
        }
        if (_groundCountFrom < TimeSpan.Zero)
            _groundCountFrom = now;
        if (now - _groundCountFrom >= GroundCountEvery)
        {
            if (_groundKnown + _groundUnknown > 0)
                _log($"🔤 Yerdeki adlar (son {GroundCountEvery.TotalMinutes:0} dk): {_groundKnown} ad tanındı, {_groundUnknown} yazı okunamadı ya da eşya değildi.");
            (_groundKnown, _groundUnknown, _groundCountFrom) = (0, 0, now);
        }
        if (_groundReading != null || items.Count == 0 || now - _groundReadAt < GroundEvery || !BotRunning || !ChatText.Available)
            return;
        _groundReadAt = now;
        var pieces = items.Take(GroundMost).Select(i => ScreenGroundNames.Cut(frame, i.Label)).ToList();
        _groundReading = Task.Run(async () =>
        {
            var names = new List<string>();
            foreach (var piece in pieces)
                names.Add(await ScreenGroundNames.Read(piece));
            return names;
        });
    }

    private void TellGround(string read, TimeSpan now, BotProfile profile)
    {
        if (GroundItem(read) is not { } item)
        {
            if (read.Length > 0)
                _groundUnknown++;
            return;
        }
        _groundKnown++;
        if (item.Info == null || _groundTold.TryGetValue(item.Name, out var told) && now - told < GroundToldAgain)
            return;
        _groundTold[item.Name] = now;
        foreach (var old in _groundTold.Where(kv => now - kv.Value >= GroundToldAgain).Select(kv => kv.Key).ToList())
            _groundTold.Remove(old);
        ItemVerdict? verdict = item.Sure ? SekoBot.Bot.VisionItems.Judge(item.Name, profile, VisionMarket)
            : SekoBot.Bot.VisionItems.JudgeBase(VisionIconBook.Base(item.Name), profile, VisionMarket);
        string what;
        if (verdict is not { } v)
            what = "artısı okunamadı; ne yapılacağı artısına göre değişiyor";
        else
        {
            string why = v.Why.IndexOf(": ", StringComparison.Ordinal) is int k and >= 0 ? v.Why[(k + 2)..] : v.Why;
            string does = v.Stay ? "tutulacak" : v.Throw ? "atılacak" : SekoBot.Bot.VisionItems.IsPotion(v.Info) ? "içilecek" : "satılacak";
            // The reason without its own last word when it says the same ("…, satılacak").
            foreach (string end in new[] { ", satılacak", ", tutulacak", ", atılacak", ", içilecek", " satılacak", " tutulacak", " atılacak", " içilecek" })
                if (why.EndsWith(end, StringComparison.Ordinal))
                {
                    why = why[..^end.Length];
                    break;
                }
            what = $"alınırsa {does}" + (why.Length > 0 ? $" ({why})" : "");
        }
        _log($"🔤 Yerde: {item.Name} → {what}.");
    }
}
