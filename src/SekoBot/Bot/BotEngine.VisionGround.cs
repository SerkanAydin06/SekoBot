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

    /// <summary>An item's name on the ground, followed frame to frame (it moves on the screen as the character walks).</summary>
    private sealed class GroundSeen(Rectangle label, TimeSpan now)
    {
        public Rectangle Label = label;
        public TimeSpan Seen = now, ReadAt = now;
        /// <summary>Null: being read; "": read, no item (the game's own writing, or not readable).</summary>
        public string? Name;
        /// <summary>Why it is important (null: it isn't).</summary>
        public string? Why;
    }

    private readonly List<GroundSeen> _groundSeen = [];
    private List<GroundSeen> _groundAsked = [];
    private static readonly TimeSpan GroundLost = TimeSpan.FromSeconds(1), GroundReadAgain = TimeSpan.FromSeconds(8),
        GroundImportantEvery = TimeSpan.FromSeconds(0.7);

    /// <summary>
    /// The names of the items on the screen read now and then (each new one told with what would be done with it) and
    /// followed: the items given back with the names known, the important ones marked (gone for even in a fight).
    /// </summary>
    private List<ScreenItem> ReadGround(Frame frame, List<ScreenItem> items, TimeSpan now, BotProfile profile)
    {
        int h = frame.Height;
        if (_groundReading is { IsCompleted: true } done)
        {
            _groundReading = null;
            if (done.IsCompletedSuccessfully)
                for (int i = 0; i < done.Result.Count && i < _groundAsked.Count; i++)
                {
                    var seen = _groundAsked[i];
                    var item = TellGround(done.Result[i], now, profile);
                    seen.Name = item?.Info != null ? item.Value.Name : "";
                    seen.Why = item is { Info: not null } known && profile.VisionGrabImportant
                        ? SekoBot.Bot.VisionItems.Important(known.Name, profile, VisionMarket, known.Sure) : null;
                }
            _groundAsked = [];
        }
        if (_groundCountFrom < TimeSpan.Zero)
            _groundCountFrom = now;
        if (now - _groundCountFrom >= GroundCountEvery)
        {
            if (_groundKnown + _groundUnknown > 0)
                _log($"🔤 Yerdeki adlar (son {GroundCountEvery.TotalMinutes:0} dk): {_groundKnown} ad tanındı, {_groundUnknown} yazı okunamadı ya da eşya değildi.");
            (_groundKnown, _groundUnknown, _groundCountFrom) = (0, 0, now);
        }
        // Each name followed to where its box is now: the nearest box alike in size (a short way since the last look).
        var marked = items.ToList();
        var owner = new GroundSeen?[items.Count];
        int alike = Math.Max(3, h / 250);
        foreach (var seen in _groundSeen.OrderByDescending(s => s.Seen))
        {
            int best = -1;
            double bestApart = h * 0.1;
            var middle = Middle(seen.Label);
            for (int j = 0; j < items.Count; j++)
            {
                var label = items[j].Label;
                if (owner[j] != null || Math.Abs(label.Width - seen.Label.Width) > alike || Math.Abs(label.Height - seen.Label.Height) > alike)
                    continue;
                var m = Middle(label);
                double apart = Math.Sqrt(Math.Pow(m.X - middle.X, 2) + Math.Pow(m.Y - middle.Y, 2));
                if (apart <= bestApart)
                    (best, bestApart) = (j, apart);
            }
            if (best < 0)
                continue;
            owner[best] = seen;
            seen.Label = items[best].Label;
            seen.Seen = now;
            if (seen.Name is { Length: > 0 } name)
                marked[best] = marked[best] with { Name = name, Important = seen.Why != null };
        }
        _groundSeen.RemoveAll(s => now - s.Seen > GroundLost);
        bool important = _groundSeen.Any(s => s.Why != null);
        if (_groundReading != null || items.Count == 0 || now - _groundReadAt < (important ? GroundImportantEvery : GroundEvery) || !BotRunning
            || !ChatText.Available)
            return marked;
        // Read: the new boxes first, then the important ones (followed close), then the others now and then.
        var ask = Enumerable.Range(0, items.Count)
            .Where(j => owner[j] is not { } s || s.Name != null && (s.Why != null || now - s.ReadAt >= GroundReadAgain))
            .OrderBy(j => owner[j] == null ? 0 : owner[j]!.Why != null ? 1 : 2)
            .Take(GroundMost).ToList();
        if (ask.Count == 0)
            return marked;
        _groundReadAt = now;
        _groundAsked = [.. ask.Select(j =>
        {
            if (owner[j] is not { } seen)
                _groundSeen.Add(seen = new GroundSeen(items[j].Label, now));
            seen.ReadAt = now;
            return seen;
        })];
        var pieces = ask.Select(j => ScreenGroundNames.Cut(frame, items[j].Label)).ToList();
        _groundReading = Task.Run(async () =>
        {
            var names = new List<string>();
            foreach (var piece in pieces)
                names.Add(await ScreenGroundNames.Read(piece));
            return names;
        });
        return marked;
    }

    private static Point Middle(Rectangle r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    /// <summary>A name read: told in the log when new (what would be done with it); the item it is (null: none).</summary>
    private (string Name, ItemInfo? Info, bool Sure)? TellGround(string read, TimeSpan now, BotProfile profile)
    {
        if (GroundItem(read) is not { } item)
        {
            if (read.Length > 0)
                _groundUnknown++;
            return null;
        }
        _groundKnown++;
        if (item.Info == null || _groundTold.TryGetValue(item.Name, out var told) && now - told < GroundToldAgain)
            return item;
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
        return item;
    }
}
