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
    private readonly object _gate = new();

    /// <summary>A page looked at: its slots as seen (true: empty).</summary>
    public void Seen(int page, bool[,] empty)
    {
        if (page is < 0 or >= Pages)
            return;
        lock (_gate)
            for (int r = 0; r < Rows; r++)
                for (int c = 0; c < Columns; c++)
                    _cells[page * PerPage + r * Columns + c] = !empty[r, c];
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
            _cells[page * PerPage + row * Columns + column] = false;
            if (tall && row + 1 < Rows)
                _cells[page * PerPage + (row + 1) * Columns + column] = false;
        }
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
    public int Picked(string name, ItemInfo? info)
    {
        lock (_gate)
        {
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
                        if (tall)
                            _cells[i + Columns] = true;
                        return tall ? 2 : 1;
                    }
            }
            return 0;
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
