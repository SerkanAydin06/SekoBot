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
    /// <summary>Stacking items picked up this session (by name): the next ones join their stack.</summary>
    private readonly HashSet<string> _stacks = new(StringComparer.CurrentCultureIgnoreCase);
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
            for (int r = 0; r < Rows; r++)
                for (int c = 0; c < Columns; c++)
                {
                    int i = page * PerPage + r * Columns + c;
                    // Empty when last seen, taken now: the bot picked it up meanwhile (wherever the game put it).
                    if (NoteNew && _cells[i] == false && !empty[r, c] && _bot.Add(i))
                        changed = true;
                    _cells[i] = !empty[r, c];
                    // Emptied meanwhile (thrown, sold, moved by the user): not the bot's any more.
                    if (empty[r, c] && _bot.Remove(i))
                    {
                        _junk.Remove(i);
                        changed = true;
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
            if (junk) _junk.Add(i); else _junk.Remove(i);
            if (row + 1 < Rows && _bot.Contains(i + Columns) && _junk.Contains(i + Columns) != junk)
            {
                if (junk) _junk.Add(i + Columns); else _junk.Remove(i + Columns);
            }
        }
        BotChanged?.Invoke();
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
            _bot.Remove(i);
            _junk.Remove(i);
            if (tall && row + 1 < Rows)
            {
                _cells[i + Columns] = false;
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

    public int Picked(string name, ItemInfo? info, bool junk = false)
    {
        int took = Place(name, info, junk);
        if (took > 0)
            BotChanged?.Invoke();
        return took;
    }

    private int Place(string name, ItemInfo? info, bool junk)
    {
        lock (_gate)
        {
            LastSlot = -1;
            if (info != null && Stacks(info) && !_stacks.Add(info.Name))
                return 0;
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
                        _bot.Add(i);
                        if (junk)
                            _junk.Add(i);
                        if (tall)
                        {
                            _cells[i + Columns] = true;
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
