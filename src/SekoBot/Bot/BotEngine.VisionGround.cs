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
    private int _groundKnown, _groundUnknown, _groundByPicture;
    private TimeSpan _groundBookSavedAt;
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
        {
            // A pet's or a costume's name that is only the start of a longer item's ("Kaplan" of "Kaplan Plaka Zırh+0",
            // "Hilal" of "Hilal kılıç+0"): the end of the label cut off (a mob over it), not a pet on the ground.
            if (info.Type is "ITEM_PET" or "ITEM_COSTUME" && SekoBot.Bot.VisionItems.StartOfLonger(info.Name))
                return null;
            // A mount is never dropped by mobs: another label read wrong (2026-12-11 21:50: "Beyaz Aslan" taken, a
            // "Beyaz Kaplan Postu" to be thrown came in). Not an event item.
            if (info.SubType == "COSTUME_MOUNT" && !SekoBot.Bot.VisionItems.IsEvent(info))
                return null;
            return (info.Name, info, true);
        }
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
        public TimeSpan Seen = now, First = now, ReadAt = now;
        public bool Asked;
        /// <summary>Reads that gave nothing (half hidden, a mob over it): read again, up to <see cref="GroundTries"/>.</summary>
        public int Failed;
        /// <summary>Null: not read yet; "": read, no item (yang, the game's own writing, or not readable).</summary>
        public string? Name;
        /// <summary>Reads that gave what may be the start of a longer name.</summary>
        public int Short;
        /// <summary>Why it is important (null: it isn't).</summary>
        public string? Why;
        /// <summary>It would be thrown once picked up: left lying.</summary>
        public bool Skip;
        /// <summary>One of the game's event items.</summary>
        public bool Event;
        /// <summary>The picture of its name when last asked of the text reader (learnt with the name read).</summary>
        public GroundPrint? Print;
        /// <summary>Its picture looked up in the book (once).</summary>
        public bool Looked;
    }

    private readonly List<GroundSeen> _groundSeen = [];
    private List<GroundSeen> _groundAsked = [];
    private int _groundSkipped;
    private static readonly TimeSpan GroundLost = TimeSpan.FromSeconds(1), GroundKept = TimeSpan.FromSeconds(6), GroundReadAgain = TimeSpan.FromSeconds(8),
        GroundImportantEvery = TimeSpan.FromSeconds(0.7), GroundEveryNew = TimeSpan.FromSeconds(0.4);
    /// <summary>A new item's name waited for this long before it is gone for unread.</summary>
    internal static readonly TimeSpan GroundWait = TimeSpan.FromSeconds(5);
    /// <summary>The highest upgrade a mob drops, as far as seen: a ground item with its upgrade unread judged up to it.</summary>
    internal const int GroundUpgradeMost = 4;
    private const int GroundTries = 3;

    /// <summary>
    /// The names of the items on the screen read (each new one told with what is done with it) and followed: the items
    /// given back with the names known, the important ones marked (gone for even in a fight), the ones that would be
    /// thrown marked to be left lying (the user: "atacağı itemleri hiç almasın zaten"), the new ones not read yet
    /// marked as waiting for their name.
    /// </summary>
    private List<ScreenItem> ReadGround(Frame frame, List<ScreenItem> items, TimeSpan now, BotProfile profile)
    {
        int h = frame.Height;
        if (_groundReading is { IsCompleted: true } done)
        {
            _groundReading = null;
            if (done.IsCompletedSuccessfully)
                for (int i = 0; i < done.Result.Count && i < _groundAsked.Count; i++)
                    TakeRead(_groundAsked[i], done.Result[i], h, now, profile, true);
            _groundAsked = [];
        }
        if (_groundCountFrom < TimeSpan.Zero)
            _groundCountFrom = now;
        if (now - _groundCountFrom >= GroundCountEvery)
        {
            if (_groundKnown + _groundUnknown > 0)
                _log($"🔤 Yerdeki adlar (son {GroundCountEvery.TotalMinutes:0} dk): {_groundKnown} ad tanındı ({_groundSkipped} tanesi atılacağı için alınmadı), " +
                     $"{_groundUnknown} yazı okunamadı ya da eşya değildi; {_groundByPicture} ad okunmadan resminden hemen tanındı " +
                     $"(defterde {GroundNameBook.Shared.Count(h)} ad resmi).");
            (_groundKnown, _groundUnknown, _groundSkipped, _groundByPicture, _groundCountFrom) = (0, 0, 0, 0, now);
        }
        bool reading = BotRunning && ChatText.Available;
        // Each name followed to where its box is now: the nearest box alike in size (a short way since the last look).
        var owner = new GroundSeen?[items.Count];
        foreach (var seen in _groundSeen.OrderByDescending(s => s.Seen))
        {
            int best = -1;
            // Lost a moment (a mob over it, the character walking fast): looked for further.
            double bestApart = h * (now - seen.Seen < TimeSpan.FromMilliseconds(300) ? 0.1 : 0.3);
            for (int j = 0; j < items.Count; j++)
            {
                if (owner[j] != null || SameBox(seen.Label, items[j].Label, h) is not { } apart)
                    continue;
                if (apart <= bestApart)
                    (best, bestApart) = (j, apart);
            }
            if (best < 0)
                continue;
            owner[best] = seen;
            seen.Label = items[best].Label;
            seen.Seen = now;
        }
        // A name read kept a few seconds while its box isn't seen (seen: a junk item lost a moment, read again, not read
        // that time: picked up as unread); the others dropped at once.
        _groundSeen.RemoveAll(s => now - s.Seen > (s.Name != null ? GroundKept : GroundLost));
        // The new boxes followed from now on (their names read next).
        if (reading)
            for (int j = 0; j < items.Count; j++)
                if (owner[j] == null)
                    _groundSeen.Add(owner[j] = new GroundSeen(items[j].Label, now));
        // A name not read yet known by its picture at once (the text reader not waited for).
        if (reading)
            for (int j = 0; j < items.Count; j++)
                if (owner[j] is { Name: null, Looked: false } unread)
                {
                    unread.Looked = true;
                    if (GroundPrint.Of(frame, items[j].Label) is { } print && KnownPicture(h, print) is { } byPicture)
                    {
                        _groundByPicture++;
                        unread.Asked = true;
                        unread.ReadAt = now;
                        TakeRead(unread, byPicture, h, now, profile, false);
                    }
                }
        if (now - _groundBookSavedAt >= TimeSpan.FromMinutes(1))
        {
            _groundBookSavedAt = now;
            Task.Run(() => GroundNameBook.Shared.SaveNow());
        }
        var marked = items.ToList();
        for (int j = 0; j < items.Count; j++)
            if (owner[j] is { } seen)
                marked[j] = marked[j] with
                {
                    Name = seen.Name is { Length: > 0 } name ? name : null,
                    Important = seen.Why != null,
                    Event = seen.Event,
                    // Its name not read after the tries: left too (the user: only what was asked for is taken; seen every
                    // night: the unread ones picked up were junk, 12 of 12).
                    Skip = (seen.Skip || seen.Name == "") && profile.VisionSkipThrown,
                    Reading = StillReading(seen.Name, profile.VisionSkipThrown, now - seen.First, reading),
                };
        bool important = _groundSeen.Any(s => s.Why != null), fresh = _groundSeen.Any(s => !s.Asked || s.Name == null);
        var every = fresh ? GroundEveryNew : important ? GroundImportantEvery : GroundEvery;
        if (_groundReading != null || items.Count == 0 || now - _groundReadAt < every || !reading)
            return marked;
        // Read: the new boxes first, then the important ones (followed close), then the others now and then.
        var ask = Enumerable.Range(0, items.Count)
            .Where(j => owner[j] is { } s && (!s.Asked || s.Name == null || s.Why != null || now - s.ReadAt >= GroundReadAgain))
            .OrderBy(j => !owner[j]!.Asked || owner[j]!.Name == null ? 0 : owner[j]!.Why != null ? 1 : 2)
            .Take(GroundMost).ToList();
        if (ask.Count == 0)
            return marked;
        _groundReadAt = now;
        _groundAsked = [.. ask.Select(j =>
        {
            var seen = owner[j]!;
            seen.Asked = true;
            seen.ReadAt = now;
            seen.Print = GroundPrint.Of(frame, items[j].Label);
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

    /// <summary>
    /// A name read for a box followed on the ground, by the text reader (<paramref name="byReader"/>: then its picture
    /// learnt when it is an item's whole name) or known by its picture in the book.
    /// </summary>
    private void TakeRead(GroundSeen seen, string result, int h, TimeSpan now, BotProfile profile, bool byReader)
    {
        // The reader read no item's name (a mob's name, a gold pile over it): its picture asked of the book, whole or
        // with part of it hidden.
        if (byReader && GroundItem(result) == null && seen.Print is { } asked && KnownPicture(h, asked) is { } byPicture)
        {
            _groundByPicture++;
            (result, byReader) = (byPicture, false);
        }
        // A name much shorter than its box: part of two labels over each other read (seen: "Hilal" of "Hilal
        // kılıç+0" under another one, taken for the pet "Hilal" and gone to): not a name; read again.
        string read = PartOfWider(result, seen.Label.Width, h) ? "" : result;
        // Maybe the start of a longer name (the label's end under another one; 2026-12-10: "Abanoz" of
        // "Abanoz Kolye+0" taken for the stone to keep, "Beyaz Altın" of "Beyaz Altın Küpe+0" for an item to
        // sell): a name read before kept; else read again, taken only when read so each time.
        if (CutShort(read))
        {
            if (seen.Name is { Length: > 0 } || ++seen.Short < GroundTries)
                return;
            // Read so each time, but its box clearly wider than the name (2026-12-11 03:51: "YeşimTaşı" gone
            // for, the junk "YeşimTaşı Küpe+0" taken; seen three times a night): not that name.
            if (PartOfWider(read, seen.Label.Width, h, 1.0))
                read = "";
        }
        var (item, skip) = TellGround(read, now, profile);
        // Read again and not read this time (half hidden, a mob over it): what was read before kept.
        if (item == null && seen.Name is { Length: > 0 })
            return;
        // Not read: tried again a few times before it counts as unreadable (seen: an unread junk item picked up).
        if (item == null && ++seen.Failed < GroundTries)
            return;
        // Yang kept by its name (picked up); "" = not read after the tries, or the game's own writing.
        seen.Name = item?.Info != null || item?.Name == "Yang" ? item!.Value.Name : "";
        seen.Why = item is { Info: not null } known && profile.VisionGrabImportant
            ? SekoBot.Bot.VisionItems.Important(known.Name, profile, VisionMarket, known.Sure) : null;
        seen.Skip = skip && seen.Why == null;
        seen.Event = item?.Info is { } read2 && SekoBot.Bot.VisionItems.IsEvent(read2);
        if (byReader && item is { Sure: true } got && (got.Info != null || got.Name == "Yang") && seen.Print is { } print)
            GroundNameBook.Shared.Learn(h, print, got.Name);
    }

    /// <summary>The name a ground name's picture is of, by the book: the whole picture, else the picture with part of it
    /// hidden (null: not known).</summary>
    private static string? KnownPicture(int h, GroundPrint print) =>
        GroundNameBook.Shared.Know(h, print) ?? GroundNameBook.Shared.KnowCovered(h, print);

    /// <summary>A ground name not read yet: the item not gone for. While the names are being read it stays so till its
    /// tries are done (2026-12-10 23:59: an unread name past 5 s, many names in the queue, taken for one to pick; the
    /// click took a junk armour); with no reading going on, only the first few seconds.</summary>
    internal static bool StillReading(string? name, bool skipThrown, TimeSpan seenFor, bool reading) =>
        name == null && skipThrown && (reading || seenFor < GroundWait);

    /// <summary>
    /// How far a box now is from a name's box seen before, if it can be the same name's: alike in size (measured from the
    /// middles), or its height alike and one end at the same place, the other end some way off (measured from that end).
    /// A shiny item's picture by its name is taken in now and then (2026-12-13: "Büyük Balta+1" 81 px, then 114 px with
    /// the axe; a new name not yet read each time: not taken, stood waiting, left as "gidip geliyordu", the user "3-4
    /// kez üzerinden geçti alamadı").
    /// </summary>
    internal static double? SameBox(Rectangle seen, Rectangle box, int h)
    {
        int alike = Math.Max(3, h / 250);
        if (Math.Abs(box.Height - seen.Height) > alike)
            return null;
        if (Math.Abs(box.Width - seen.Width) <= alike)
            return Apart(Middle(box), Middle(seen));
        if (Math.Abs(box.Width - seen.Width) > h * 0.05)
            return null;
        int y = box.Y + box.Height / 2, was = seen.Y + seen.Height / 2;
        double ends = Math.Min(Apart(new(box.Left, y), new(seen.Left, was)), Apart(new(box.Right, y), new(seen.Right, was)));
        // Only right by it (no other name of another width taken for it from further).
        return ends <= h * 0.03 ? ends : null;
    }

    private static double Apart(Point a, Point b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    private static Point Middle(Rectangle r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    /// <summary>
    /// Whether a name read is much shorter than its label's box (two labels over each other, only part read). A letter is
    /// about 6.5 px wide at a 1000 px high screen, the box's edges about 12 px ("Kurt Postu" 60 px, "Yang" 33 px).
    /// </summary>
    /// <summary>A ground name read that may be the start of a longer item's name: another item's name goes on from it
    /// ("Bakır" → "Bakır Küpe+0"), or an item with an upgrade read without it ("Buz Yelpazesi" → "Buz Yelpazesi+0").</summary>
    internal static bool CutShort(string read)
    {
        // Its upgrade not read ("Bambu Derisi Ayakkabı+?"; 2026-12-11 01:08 gone for as maybe worth selling, a junk shoe):
        // read again too before it is judged without it.
        if (GroundItem(read) is { Info: not null, Sure: false })
            return true;
        if (GroundItem(read) is not { Info: { } info, Sure: true })
            return false;
        string t = ScreenGroundNames.Tidy(read);
        return SekoBot.Bot.VisionItems.StartOfLonger(info.Name) || SekoBot.Bot.VisionItems.StartOfLonger(t)
               || SekoBot.Bot.VisionItems.EndOfLonger(t)
               || !info.Name.Contains('+') && SekoBot.Bot.VisionItems.Find(info.Name + "+0") != null;
    }

    internal static bool PartOfWider(string read, int labelWidth, int height, double wider = 1.6)
    {
        int letters = ScreenGroundNames.Tidy(read).Length;
        if (letters < 3)
            return false;
        double expected = letters * height * 0.0065 + height * 0.012;
        return labelWidth > expected * wider + height * 0.01;
    }

    /// <summary>A name read: told in the log when new (what is done with it); the item it is (null: none), and whether
    /// it would be thrown once picked up (then left lying).</summary>
    private ((string Name, ItemInfo? Info, bool Sure)? Item, bool Skip) TellGround(string read, TimeSpan now, BotProfile profile)
    {
        if (GroundItem(read) is not { } item)
        {
            if (read.Length > 0)
                _groundUnknown++;
            return (null, false);
        }
        _groundKnown++;
        if (item.Info == null)
            return (item, false);
        ItemVerdict? verdict = item.Sure ? SekoBot.Bot.VisionItems.Judge(item.Name, profile, VisionMarket)
            // Its upgrade never read: judged as mobs drop them (+0…+4; 2026-12-11 04:00 a 100 yang shoe taken as maybe a dear +9).
            : SekoBot.Bot.VisionItems.JudgeBase(VisionIconBook.Base(item.Name), profile, VisionMarket, upTo: GroundUpgradeMost);
        bool skip = verdict is { Throw: true } && SekoBot.Bot.VisionItems.Important(item.Name, profile, VisionMarket, item.Sure) == null;
        if (skip && profile.VisionSkipThrown)
            _groundSkipped++;
        if (_groundTold.TryGetValue(item.Name, out var told) && now - told < GroundToldAgain)
            return (item, skip);
        _groundTold[item.Name] = now;
        foreach (var old in _groundTold.Where(kv => now - kv.Value >= GroundToldAgain).Select(kv => kv.Key).ToList())
            _groundTold.Remove(old);
        string what;
        if (verdict is not { } v)
            what = "alınacak (artısı okunamadı; ne yapılacağı artısına göre değişiyor)";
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
            string reason = why.Length > 0 ? $" ({why})" : "";
            what = skip && profile.VisionSkipThrown ? $"alınmıyor, atılacak eşya{reason}"
                : skip ? $"alınırsa atılacak{reason}" : $"alınacak, sonra {does}{reason}";
        }
        _log($"🔤 Yerde: {item.Name} → {what}.");
        return (item, skip);
    }
}
