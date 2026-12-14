using SekoBot.Config;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// The important items (an event item, one worth a lot, one the list says to keep) kept in mind by where they lie on the
/// little map, gone back to when their name went off the screen (the user, 2026-12-14: "etkinlik eşyalarını kesinlikle
/// kaçırmamak lazım … 2-3 saatte kazandığımız tüm yangı sadece 1 etkinlik eşyasında kazanabiliriz"; seen that day: a
/// Futbol Topu, a Gümüş Define Sandığı and a Kırmızı Ot forgotten after a fight, the area's limit or emptying the bag).
/// One is forgotten only once taken, seen gone from its place, someone else's to the end, or after a long while.
/// </summary>
internal sealed partial class VisionBrain
{
    private sealed class WantedItem
    {
        public string Name = "";
        /// <summary>Where it lies on the little map.</summary>
        public (double X, double Y) At;
        /// <summary>Its place by the screen's scale (else only where the character stood when it was seen).</summary>
        public bool Sure;
        public TimeSpan First, Seen;
        /// <summary>Since when it isn't seen though the character is at its place.</summary>
        public TimeSpan? Missing;
    }

    private readonly List<WantedItem> _wanted = [];
    /// <summary>The important item being gone back to (null: none).</summary>
    private WantedItem? _seeking;

    /// <summary>The important items kept in mind (tests, the status line).</summary>
    internal int WantedCount => _wanted.Count;
    /// <summary>Going back to an important item's place.</summary>
    public bool Seeking => _seeking != null;

    /// <summary>An important item kept in mind at most this long (the game takes drops off the ground after a while).</summary>
    internal static readonly TimeSpan WantedKeep = TimeSpan.FromMinutes(6);
    /// <summary>Gone back to from at most this far (m); further: forgotten.</summary>
    internal const double WantedMostMetres = 60;
    /// <summary>The same item when seen this near its kept place (m): by the scale; by the character's place only.</summary>
    internal const double WantedSameMetres = 3, WantedRoughMetres = 12;
    /// <summary>At its place (m) and not seen this long: gone (taken by someone, or off the ground).</summary>
    internal const double WantedAtMetres = 2;
    internal static readonly TimeSpan WantedGoneAfter = TimeSpan.FromSeconds(3);
    /// <summary>Followed out past the area's limit by at most this (m) for an important item.</summary>
    internal const double WantedBeyondMetres = 25;

    private static double Apart((double X, double Y) a, (double X, double Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    /// <summary>Each look: the important items on the screen kept in mind by their place; the ones at their place and not
    /// seen, or too old, forgotten (told).</summary>
    private void KeepWanted(VisionView view, TimeSpan now, List<BotAction> actions)
    {
        int h = view.State.Height;
        double perMetre = MinimapTracker.PixelsPerMetre(h);
        var seenNames = new HashSet<string>();
        if (view.Map is { } fix)
            foreach (var item in view.Items)
            {
                if (!item.Important || item.Skip || item.Name is not { Length: > 0 } name)
                    continue;
                seenNames.Add(name);
                var lies = Lies(item, h);
                bool sure = MobOnMap(lies, view) is not null;
                var at = MobOnMap(lies, view) ?? (fix.X, fix.Y);
                var same = _wanted.Where(w => w.Name == name && Apart(w.At, at) <= perMetre * (sure && w.Sure ? WantedSameMetres : WantedRoughMetres))
                    .OrderBy(w => Apart(w.At, at)).FirstOrDefault();
                if (same == null)
                    _wanted.Add(same = new WantedItem { Name = name, First = now });
                // A rough place not put over a sure one.
                if (sure || !same.Sure)
                    (same.At, same.Sure) = (at, sure);
                same.Seen = now;
                same.Missing = null;
            }
        foreach (var w in _wanted.ToList())
        {
            if (now - w.First >= WantedKeep)
            {
                Forget(w, actions, $"⭐ Önemli eşya ({w.Name}) {WantedKeep.TotalMinutes:0} dakikada alınamadı; artık aranmıyor.");
                continue;
            }
            if (view.Map is not { } here || seenNames.Contains(w.Name))
                continue;
            double away = Apart(w.At, (here.X, here.Y)) / perMetre;
            if (away > WantedMostMetres)
            {
                Forget(w, actions, $"⭐ Önemli eşya ({w.Name}) {away:0} m geride kaldı; artık aranmıyor.");
                continue;
            }
            // At its place and its name not on the screen: gone.
            if (away <= (w.Sure ? WantedAtMetres : WantedAtMetres * 2))
            {
                w.Missing ??= now;
                if (now - w.Missing.Value >= (w.Sure ? WantedGoneAfter : WantedGoneAfter * 2))
                    Forget(w, actions, $"⭐ Önemli eşyanın ({w.Name}) yerine gelindi, yerde yok (başkası almış ya da kaybolmuş).");
            }
            else
                w.Missing = null;
        }
    }

    private void Forget(WantedItem w, List<BotAction> actions, string note)
    {
        _wanted.Remove(w);
        if (_seeking == w)
            _seeking = null;
        actions.Add(new NoteAction(note));
    }

    /// <summary>An important item taken (its name gone right after the pickup key): no more kept in mind.</summary>
    private void WantedTaken(string? name, VisionView view)
    {
        if (name == null || view.Map is not { } fix)
            return;
        if (_wanted.Where(w => w.Name == name).OrderBy(w => Apart(w.At, (fix.X, fix.Y))).FirstOrDefault() is { } got)
        {
            _wanted.Remove(got);
            if (_seeking == got)
                _seeking = null;
        }
    }

    /// <summary>
    /// An important item kept in mind and its name not on the screen: walked back to its place (its name seen again, it
    /// is taken as any other). Not while a mob hits with its bar showing, the HP low, or the bag full (emptied first).
    /// </summary>
    private bool SeekWanted(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions, bool hit, double hp,
        double mostMetres = double.MaxValue)
    {
        if (_wanted.Count == 0 || !p.PickUpDrops || view.BagFull || _wanted.All(w => !FitsName(w.Name)) || view.Map is not { } fix || !HeadingKnown
            || hit && view.State.HasTarget || hp < p.PotionHpBelow || OnMetin)
        {
            _seeking = null;
            return false;
        }
        // One on the screen: taken the usual way.
        if (view.Items.Any(i => i.Important && !i.Skip))
        {
            _seeking = null;
            return false;
        }
        var go = _wanted.OrderBy(w => Apart(w.At, (fix.X, fix.Y))).First();
        double perMetre = MinimapTracker.PixelsPerMetre(view.State.Height);
        if (Apart(go.At, (fix.X, fix.Y)) > mostMetres * perMetre)
        {
            _seeking = null;
            return false;
        }
        if (_seeking != go)
        {
            _seeking = go;
            actions.Add(new NoteAction($"⭐ Önemli eşyanın ({go.Name}) yerine geri dönülüyor ({Apart(go.At, (fix.X, fix.Y)) / perMetre:0} m)."));
        }
        _goal = null;
        _lastItem = null;
        Enter(BotPhase.Looting, now);
        double mx = go.At.X - fix.X, my = go.At.Y - fix.Y;
        // At its place: stood a moment (its name comes up, or it is seen gone).
        if (Math.Sqrt(mx * mx + my * my) <= perMetre * WantedAtMetres * 0.7)
        {
            SetMoves([], actions);
            return true;
        }
        WalkMap(mx, my, view, now, p, actions, "önemli eşyanın yerine giderken yürüyemiyor");
        return true;
    }

    /// <summary>On the way an important item kept in mind is gone back to from at most this far (m).</summary>
    internal const double TripWantedMetres = 20;
    private bool _tripLootTold;

    /// <summary>
    /// On the way to the seller or back: an important item on the screen (an event item dropped by a mob fought on the
    /// way; before the trip walked on and left it: the user 2026-12-14 "5. maddeyi de kapat") taken, or one just out of
    /// sight gone back to; then the way walked on (its clock not counting the while).
    /// </summary>
    private bool TripLoot(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions, bool hit, double hp)
    {
        if (!p.PickUpDrops || hp < p.PotionHpBelow || view.BagFull || hit && view.State.HasTarget)
            return false;
        bool precious = view.Items.Any(i => i.Important && !i.Skip && !i.Reading);
        bool busy;
        if (precious || _lastItem != null && _lastItemImportant)
        {
            if (!_tripLootTold && view.Items.FirstOrDefault(i => i.Important && !i.Skip) is { Name: { } name })
                actions.Add(new NoteAction($"⭐ Yolda önemli eşya ({name}): yoldan çıkılıp alınıyor, sonra yola devam edilecek."));
            _tripLootTold = true;
            busy = Loot(view, now, p, actions);
        }
        else
        {
            if (_lastItem != null)
            {
                _lastItem = null;
                SetMoves([], actions);
            }
            busy = SeekWanted(view, now, p, actions, hit, hp, TripWantedMetres);
        }
        if (!busy)
        {
            _tripLootTold = false;
            return false;
        }
        // The way's clocks wait meanwhile (no "not getting nearer", no "stuck").
        _tripBestAt = now;
        _tripMoved = null;
        var gap = view.State.Time - _tripLootAt;
        if (_tripSince != TimeSpan.MinValue && gap > TimeSpan.Zero && gap < TimeSpan.FromSeconds(2))
            _tripSince += gap;
        _tripLootAt = view.State.Time;
        TripWalking = false;
        return true;
    }

    private TimeSpan _tripLootAt;

    /// <summary>Following an important item (on the screen or kept in mind) not too far out: the area's limit waits.</summary>
    private bool ChasingPrecious(VisionView view, BotProfile p)
    {
        if (_seeking == null && !(_lastItem != null && _lastItemImportant))
            return false;
        if (view.Map is not { } fix || _home is not Point home)
            return true;
        double r = AreaPx(p, view.State.Height) + WantedBeyondMetres * MinimapTracker.PixelsPerMetre(view.State.Height);
        return Math.Sqrt(Math.Pow(fix.X - home.X, 2) + Math.Pow(fix.Y - home.Y, 2)) <= r;
    }
}
