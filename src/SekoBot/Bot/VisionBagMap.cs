using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: which bag slots are taken, by the looks at the inventory and the items picked up since. The game puts
/// a picked item in the first slot it fits in (page by page, row by row, left to right); a tall item (armour, a
/// sword, ...) takes that slot and the one under it; potions and materials already in the bag only add to their
/// stack (the user: "envantere baktı 30 yer var ve 2 yer tutan bişey aldı, yeri 28 olarak bilmesi lazım").
/// Each look at the inventory sets the pages looked at right again. Pure logic: the engine feeds it.
/// </summary>
internal sealed class VisionBagMap
{
    public const int Pages = 4, Rows = 8, Columns = CharacterProgress.Columns;
    private const int PerPage = Rows * Columns;

    /// <summary>Each slot (page, row, column in order): null not known, true taken, false empty.</summary>
    private readonly bool?[] _cells = new bool?[Pages * PerPage];
    private readonly bool[] _locked = new bool[Pages];
    /// <summary>
    /// Each slot's item as known (null: not known): its name (with "+N" when picked up by the bot; without, when known
    /// by its picture only) and how many (a stack: up to <see cref="CharacterProgress.FullStack"/>; 0: not read).
    /// </summary>
    private readonly string?[] _names = new string?[Pages * PerPage];
    private readonly int[] _counts = new int[Pages * PerPage];
    /// <summary>The slots a tall item starts in (it fills the one under it too).</summary>
    private readonly HashSet<int> _tallTop = [];

    /// <summary>Whether an item by this name fills two slots (its name with or without "+N"), looked up once.</summary>
    private static bool TallName(string name)
    {
        lock (TallNames)
        {
            if (TallNames.TryGetValue(name, out bool tall))
                return tall;
            var info = VisionItems.Find(name) ?? (name.Contains('+') ? null : VisionItems.Find(name + "+0"));
            return TallNames[name] = info != null && CharacterProgress.TwoSlots(info.Vnum);
        }
    }

    private static readonly Dictionary<string, bool> TallNames = [];

    /// <summary>The slots (a tall item's upper one) the bot put an item in by the chat's name, its picture not learnt
    /// from it yet: the next looks learn the picture under that name (the user: "tüm gece açık kaldığı halde çok eşya
    /// tanımamış": the pictures were learnt from item menus and the seller only).</summary>
    private readonly HashSet<int> _placed = [];

    private void Forget(int i)
    {
        _placed.Remove(i);
        (_names[i], _counts[i]) = (null, 0);
        _tallTop.Remove(i);
        if (i >= Columns && _tallTop.Remove(i - Columns))
            (_names[i - Columns], _counts[i - Columns]) = (null, 0);
    }
    /// <summary>The slots the bot put an item in itself (picked up): only these may be thrown or sold; the user's own
    /// items (and a stack the bot only added to) are never touched (the user: "benim aldığım itemlere kesinlikle
    /// dokunmayacak, sadece kendi topladığı itemler için").</summary>
    private readonly HashSet<int> _bot = [];
    /// <summary>The bot's slots whose item is to be thrown (judged when picked up, by its name).</summary>
    private readonly HashSet<int> _junk = [];
    /// <summary>In the file a slot to be thrown is kept as its number plus this.</summary>
    private const int JunkMark = 1000;
    /// <summary>The bot's slots changed (to be kept in the file).</summary>
    public event Action? BotChanged;
    private readonly object _gate = new();

    /// <summary>The bot started: what was seen before forgotten (what the user put in the bag meanwhile isn't the bot's).</summary>
    public void ForgetSeen()
    {
        lock (_gate)
        {
            Array.Clear(_cells);
            Array.Clear(_potionAt);
            Array.Clear(_names);
            Array.Clear(_counts);
            _tallTop.Clear();
        }
    }

    /// <summary>The slots a potion was in at the last look.</summary>
    private readonly bool[] _potionAt = new bool[Pages * PerPage];

    /// <summary>A page looked at: a slot that held a potion and holds something else now (the stack ran out, an item
    /// picked up went there) is the bot's.</summary>
    public void PotionsSeen(int page, Func<int, int, bool> empty, Func<int, int, bool> potion)
    {
        if (page is < 0 or >= Pages)
            return;
        bool changed = false;
        lock (_gate)
            for (int r = 0; r < Rows; r++)
                for (int c = 0; c < Columns; c++)
                {
                    int i = page * PerPage + r * Columns + c;
                    bool isEmpty = empty(r, c), isPotion = !isEmpty && potion(r, c);
                    if (_potionAt[i] && !isEmpty && !isPotion && _bot.Add(i))
                    {
                        _cells[i] = true;
                        changed = true;
                    }
                    // A potion is never taken as the bot's (the user's bought ones were shown "to sell / throw").
                    if (isPotion && _bot.Remove(i))
                    {
                        _junk.Remove(i);
                        changed = true;
                    }
                    _potionAt[i] = isPotion;
                }
        if (changed)
            BotChanged?.Invoke();
    }

    /// <summary>A slot found taken that was empty at the last look counts as the bot's (it only picks up meanwhile).</summary>
    public bool NoteNew { get; set; } = true;

    /// <summary>A page looked at: its slots as seen (true: empty).</summary>
    public void Seen(int page, bool[,] empty)
    {
        if (page is < 0 or >= Pages)
            return;
        bool changed = false;
        lock (_gate)
        {
            for (int r = 0; r < Rows; r++)
                for (int c = 0; c < Columns; c++)
                {
                    int i = page * PerPage + r * Columns + c;
                    // Empty when last seen, taken now: the bot picked it up meanwhile (wherever the game put it).
                    if (NoteNew && _cells[i] == false && !empty[r, c] && _bot.Add(i))
                        changed = true;
                    _cells[i] = !empty[r, c];
                    if (empty[r, c])
                        Forget(i);
                    // Emptied meanwhile (thrown, sold, moved by the user): not the bot's any more.
                    if (empty[r, c] && _bot.Remove(i))
                    {
                        _junk.Remove(i);
                        changed = true;
                    }
                }
            // The slots under the named ones known now: a tall item joined with its lower half. At the first look after
            // a start the names came before the slots were known (seen: a spear and a sword shown as two half items, the
            // lower half counted as one more to throw; the user: "yan panelde yanlış gözüküyor").
            for (int r = 0; r < Rows; r++)
                for (int c = 0; c < Columns; c++)
                {
                    int i = page * PerPage + r * Columns + c;
                    if (r > 0 && _tallTop.Contains(i - Columns))
                        continue;
                    changed |= MarkTall(i, r);
                }
        }
        if (changed)
            BotChanged?.Invoke();
    }

    /// <summary>Whether the bot put the item in this slot (or the one over it, for a tall one).</summary>
    public bool IsBot(int page, int row, int column)
    {
        lock (_gate)
            return _bot.Contains(page * PerPage + row * Columns + column);
    }

    /// <summary>The bot's slots (for the file) / set from the file.</summary>
    public int[] BotSlots
    {
        get { lock (_gate) return [.. _bot.Order().Select(i => _junk.Contains(i) ? i + JunkMark : i)]; }
        set
        {
            lock (_gate)
            {
                _bot.Clear();
                _junk.Clear();
                foreach (int v in value)
                {
                    int i = v >= JunkMark ? v - JunkMark : v;
                    if (i < 0 || i >= _cells.Length)
                        continue;
                    _bot.Add(i);
                    if (v >= JunkMark)
                        _junk.Add(i);
                }
            }
        }
    }

    public int BotCount { get { lock (_gate) return _bot.Count; } }

    /// <summary>
    /// The names of the bot's items (by the chat, with "+N"), slot by slot, for the file / put back from it after a
    /// restart: an item new in the bag glows in the game till pointed at, its picture isn't known then (2026-12-09: after
    /// an update most of the bot's items were shown as blue and red squares with nothing known of them).
    /// </summary>
    public Dictionary<int, string> BotNames
    {
        get
        {
            lock (_gate)
                return _bot.Where(i => _names[i] != null && !(i >= Columns && _tallTop.Contains(i - Columns)))
                    .ToDictionary(i => i, i => _names[i]!);
        }
        set
        {
            lock (_gate)
                foreach (var (i, name) in value)
                    if (i >= 0 && i < _names.Length && _bot.Contains(i) && _cells[i] != false && _names[i] == null)
                        _names[i] = name;
        }
    }

    /// <summary>A bot's slot whose item is to go (thrown or sold).</summary>
    public bool IsJunk(int page, int row, int column)
    {
        lock (_gate)
            return _junk.Contains(page * PerPage + row * Columns + column);
    }

    /// <summary>The bot's slots whose item is to go.</summary>
    public int JunkCount { get { lock (_gate) return _junk.Count; } }

    /// <summary>The bag looked at, the item in a bot's slot judged again by its name read there.</summary>
    public void Judged(int page, int row, int column, bool junk)
    {
        lock (_gate)
        {
            int i = page * PerPage + row * Columns + column;
            if (!_bot.Contains(i))
                return;
            bool changed = junk ? _junk.Add(i) : _junk.Remove(i);
            if (row + 1 < Rows && _bot.Contains(i + Columns) && _junk.Contains(i + Columns) != junk)
            {
                if (junk) _junk.Add(i + Columns); else _junk.Remove(i + Columns);
                changed = true;
            }
            if (!changed)
                return;
        }
        BotChanged?.Invoke();
    }

    /// <summary>Whether this slot is the lower half of a tall item over it.</summary>
    public bool LowerHalf(int page, int row, int column)
    {
        lock (_gate)
            return row > 0 && _tallTop.Contains(page * PerPage + (row - 1) * Columns + column);
    }

    /// <summary>An item to be left in the bag: its slot (and the one under a tall item) no longer the bot's — never
    /// thrown, sold or looked at again, as the user's own.</summary>
    public void Release(int page, int row, int column, bool tall)
    {
        if (page is < 0 or >= Pages || row is < 0 or >= Rows || column is < 0 or >= Columns)
            return;
        Release(page * PerPage + row * Columns + column, tall);
    }

    public void Release(int slot, bool tall)
    {
        if (slot < 0 || slot >= _cells.Length)
            return;
        lock (_gate)
        {
            _bot.Remove(slot);
            _junk.Remove(slot);
            if (tall && slot % PerPage / Columns + 1 < Rows)
            {
                _bot.Remove(slot + Columns);
                _junk.Remove(slot + Columns);
            }
        }
        BotChanged?.Invoke();
    }

    /// <summary>
    /// The bot's items whose names are known judged again (the item list or the settings changed): to be kept ones no
    /// longer the bot's, the rest to go or to be sold as the new verdict says (the user: a "Tut" ticked after the item was
    /// picked was still shown "satılacak"). <paramref name="judge"/>: null when it can't be told. Returns how many are kept now.
    /// </summary>
    public int Rejudge(Func<string, ItemVerdict?> judge)
    {
        int kept = 0;
        bool changed = false;
        lock (_gate)
        {
            foreach (int i in _bot.Order().ToList())
            {
                if (!_bot.Contains(i) || _names[i] is not { } name || (i % PerPage / Columns > 0 && _tallTop.Contains(i - Columns)))
                    continue;
                if (judge(name) is not { } verdict)
                    continue;
                bool tall = _tallTop.Contains(i) && i % PerPage / Columns + 1 < Rows;
                foreach (int k in tall ? new[] { i, i + Columns } : [i])
                {
                    if (verdict.Stay)
                    {
                        changed |= _bot.Remove(k);
                        _junk.Remove(k);
                    }
                    else if (verdict.Throw)
                        changed |= _junk.Add(k);
                    else
                        changed |= _junk.Remove(k);
                }
                if (verdict.Stay)
                    kept++;
            }
        }
        if (changed)
            BotChanged?.Invoke();
        return kept;
    }

    /// <summary>A page that isn't opened yet (locked): no slot of it counts.</summary>
    public void Lock(int page)
    {
        if (page is >= 0 and < Pages)
            lock (_gate)
                _locked[page] = true;
    }

    /// <summary>A slot emptied (an item thrown from it): it and, for a tall item, the one under it.</summary>
    public void Emptied(int page, int row, int column, bool tall)
    {
        if (page is < 0 or >= Pages || row is < 0 or >= Rows || column is < 0 or >= Columns)
            return;
        lock (_gate)
        {
            int i = page * PerPage + row * Columns + column;
            _cells[i] = false;
            Forget(i);
            _bot.Remove(i);
            _junk.Remove(i);
            if (tall && row + 1 < Rows)
            {
                _cells[i + Columns] = false;
                Forget(i + Columns);
                _bot.Remove(i + Columns);
                _junk.Remove(i + Columns);
            }
        }
        BotChanged?.Invoke();
    }

    /// <summary>Free slots of the open pages (-1: one of them not looked at yet).</summary>
    public int Free
    {
        get
        {
            lock (_gate)
            {
                int free = 0;
                for (int p = 0; p < Pages; p++)
                {
                    if (_locked[p])
                        continue;
                    for (int i = p * PerPage; i < (p + 1) * PerPage; i++)
                    {
                        if (_cells[i] is not bool taken)
                            return -1;
                        if (!taken)
                            free++;
                    }
                }
                return free;
            }
        }
    }

    /// <summary>Whether a picked item stacks (potions, materials).</summary>
    internal static bool Stacks(ItemInfo info) => info.Type is "ITEM_USE" or "ITEM_MATERIAL";

    /// <summary>
    /// An item picked up (the chat said so): put where the game puts it. Returns the slots it took (0: added to a
    /// stack, or the bag not known; 1 or 2).
    /// </summary>
    /// <param name="junk">Its verdict: to be thrown when the bag fills.</param>
    /// <summary>The slot the last item picked up went to (-1: none, a stack, or not known).</summary>
    public int LastSlot { get; private set; } = -1;

    public int Picked(string name, ItemInfo? info, bool junk = false, int count = 1)
    {
        int took = Place(name, info, junk, Math.Max(1, count));
        if (took > 0)
            BotChanged?.Invoke();
        return took;
    }

    private int Place(string name, ItemInfo? info, bool junk, int count)
    {
        lock (_gate)
        {
            LastSlot = -1;
            string named = info?.Name ?? name;
            if (info != null && Stacks(info))
            {
                // Onto the stacks of it in the bag first (page by page, as the game does), each up to its limit; what
                // is left over starts a new stack.
                string key = Key(named);
                for (int i = 0; i < _cells.Length && count > 0; i++)
                    if (!_locked[i / PerPage] && _cells[i] == true && _names[i] is { } there && Key(there) == key
                        && (_counts[i] == 0 || _counts[i] < CharacterProgress.FullStack))
                    {
                        int room = _counts[i] == 0 ? count : Math.Min(count, CharacterProgress.FullStack - _counts[i]);
                        if (_counts[i] > 0)
                            _counts[i] += room;
                        count -= room;
                    }
                if (count == 0)
                    return 0;
            }
            bool tall = info != null && CharacterProgress.TwoSlots(info.Vnum);
            for (int p = 0; p < Pages; p++)
            {
                if (_locked[p])
                    continue;
                for (int r = 0; r < Rows; r++)
                    for (int c = 0; c < Columns; c++)
                    {
                        int i = p * PerPage + r * Columns + c;
                        if (_cells[i] is null)
                            return 0; // not looked at: not known where it went
                        if (_cells[i] == true)
                            continue;
                        if (tall && (r + 1 >= Rows || _cells[i + Columns] != false))
                            continue;
                        _cells[i] = true;
                        LastSlot = i;
                        _placed.Add(i);
                        (_names[i], _counts[i]) = (named, count);
                        _bot.Add(i);
                        if (junk)
                            _junk.Add(i);
                        if (tall)
                        {
                            _cells[i + Columns] = true;
                            (_names[i + Columns], _counts[i + Columns]) = (named, 1);
                            _tallTop.Add(i);
                            _bot.Add(i + Columns);
                            if (junk)
                                _junk.Add(i + Columns);
                        }
                        return tall ? 2 : 1;
                    }
            }
            return 0;
        }
    }

    /// <summary>Whether a page looks as the map has it (every slot known taken or empty as seen): where the items picked
    /// up went is then sure.</summary>
    public bool Agrees(int page, Func<int, int, bool> empty)
    {
        if (page is < 0 or >= Pages)
            return false;
        lock (_gate)
        {
            if (_locked[page])
                return false;
            for (int r = 0; r < Rows; r++)
                for (int c = 0; c < Columns; c++)
                    if (_cells[page * PerPage + r * Columns + c] is not bool taken || taken == empty(r, c))
                        return false;
            return true;
        }
    }

    /// <summary>The chat's name of the item the bot put in this slot (a tall one's upper slot), its picture not learnt
    /// yet (null: none).</summary>
    public string? PlacedName(int page, int row, int column)
    {
        if (page is < 0 or >= Pages || row is < 0 or >= Rows || column is < 0 or >= Columns)
            return null;
        int i = page * PerPage + row * Columns + column;
        lock (_gate)
            return _placed.Contains(i) && _cells[i] == true ? _names[i] : null;
    }

    /// <summary>The name known for the slot's item now (null: none).</summary>
    public string? NameAt(int page, int row, int column)
    {
        if (page is < 0 or >= Pages || row is < 0 or >= Rows || column is < 0 or >= Columns)
            return null;
        int i = page * PerPage + row * Columns + column;
        lock (_gate)
            return _cells[i] != false ? _names[i] : null;
    }

    /// <summary>The slot's picture learnt (or known): not learnt again.</summary>
    public void Learnt(int page, int row, int column)
    {
        lock (_gate)
            _placed.Remove(page * PerPage + row * Columns + column);
    }

    /// <summary>A name as compared (its letters only, its "+N" too).</summary>
    private static string Key(string name) => VisionItems.Plain(name);

    /// <summary>
    /// A slot looked at: the item known by its picture (its name without "+N"; null: not known) and how many its
    /// number says (null: not read). A name already known for it (with its "+N") is kept when it is the same item.
    /// </summary>
    public void Named(int page, int row, int column, string? name, int? count)
    {
        if (page is < 0 or >= Pages || row is < 0 or >= Rows || column is < 0 or >= Columns)
            return;
        lock (_gate)
        {
            int i = page * PerPage + row * Columns + column;
            // The lower half of a tall item over it: that item (its picture there would be taken for another).
            if (row > 0 && _tallTop.Contains(i - Columns))
                return;
            if (name != null && !(_names[i] is { } had && Key(VisionIconBook.Base(had)) == Key(name)))
                _names[i] = name;
            if (count is int n)
                _counts[i] = n;
            MarkTall(i, row);
        }
    }

    /// <summary>A slot's item, as known now, marked as filling the slot under it too (a tall one) or not. True when
    /// the bot's slots changed (a bot's tall item's lower half made the same as its upper one).</summary>
    private bool MarkTall(int i, int row)
    {
        var known = _cells[i] == true ? _names[i] : null;
        if (known != null && row + 1 < Rows && _cells[i + Columns] == true && TallName(known))
        {
            _tallTop.Add(i);
            (_names[i + Columns], _counts[i + Columns]) = (known, 1);
            // The lower half is the same item: the bot's as its upper one, to be thrown or sold as it is (as when picked).
            if (_bot.Contains(i))
            {
                bool changed = _bot.Add(i + Columns);
                changed |= _junk.Contains(i) ? _junk.Add(i + Columns) : _junk.Remove(i + Columns);
                return changed;
            }
        }
        else
            _tallTop.Remove(i);
        return false;
    }

    /// <summary>The open pages' slots' items (as <see cref="Slots"/>): name (null: not known) and how many.</summary>
    public (string? Name, int Count, bool Tall)[] Items()
    {
        lock (_gate)
            return [.. Enumerable.Range(0, Pages).Where(p => !_locked[p])
                .SelectMany(p => Enumerable.Range(p * PerPage, PerPage))
                .Select(i => (_cells[i] == true ? _names[i] : null, _counts[i], _cells[i] == true && _tallTop.Contains(i)))];
    }

    /// <summary>The open pages' slots for the side panel (page by page, row by row): empty, the user's, the bot's;
    /// null when not all looked at.</summary>
    public BotEngine.SlotKind[]? Slots()
    {
        lock (_gate)
        {
            var open = Enumerable.Range(0, Pages).Where(p => !_locked[p]).ToList();
            if (open.Count == 0)
                return null;
            var slots = new List<BotEngine.SlotKind>(open.Count * PerPage);
            foreach (int p in open)
                for (int i = p * PerPage; i < (p + 1) * PerPage; i++)
                {
                    if (_cells[i] is not bool t)
                        return null;
                    slots.Add(!t ? BotEngine.SlotKind.Empty
                        : !_bot.Contains(i) ? BotEngine.SlotKind.Kept
                        : _junk.Contains(i) ? BotEngine.SlotKind.Throw : BotEngine.SlotKind.Bot);
                }
            return [.. slots];
        }
    }

    /// <summary>The open pages' slots for the side panel (page by page, row by row): null when not all looked at.</summary>
    public bool[]? Taken()
    {
        lock (_gate)
        {
            var open = Enumerable.Range(0, Pages).Where(p => !_locked[p]).ToList();
            if (open.Count == 0)
                return null;
            var taken = new List<bool>(open.Count * PerPage);
            foreach (int p in open)
                for (int i = p * PerPage; i < (p + 1) * PerPage; i++)
                {
                    if (_cells[i] is not bool t)
                        return null;
                    taken.Add(t);
                }
            return [.. taken];
        }
    }
}
