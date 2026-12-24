using System.Text.Json;
using SekoBot.Config;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// Which bag items the bot picked up itself without wanting them (slot, item) — the pickup key takes
/// the closest item — so only those are thrown and the user's own things, and what was wanted when it
/// was picked (an event's reward, also after the event), stay. Watches the bag: an item that comes in
/// while the bot runs and isn't wanted then is junk;
/// one only moved to another slot keeps what it was; what leaves the bag is forgotten. Kept in a file
/// per character, so a restart (an update) still knows what the bot picked before.
/// </summary>
internal sealed class PickedItems
{
    /// <summary>
    /// A bag read with this many fewer items is believed only when it stays so for <see cref="BelieveAfter"/>
    /// (a read can fail: loading a map, a reconnect). The bot throws and sells one item at a time, so a real bag
    /// never loses several at once in a moment; forgetting on a bad read lost what the bot had picked for good.
    /// </summary>
    private const int DropLimit = 3;
    internal static readonly TimeSpan BelieveAfter = TimeSpan.FromSeconds(10);
    /// <summary>The clock (tests set it).</summary>
    internal Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;

    private readonly HashSet<(int Slot, int Vnum)> _picked = [];
    private Dictionary<(int Slot, int Vnum), int>? _last;
    private DateTime? _shrunkSince;
    private string _character = "";
    private readonly string _prefix;

    /// <param name="prefix">The file name start: "bot-istenmeyen-" (picked without wanting them) or
    /// "bot-topladi-" (everything the bot picked up, for selling).</param>
    public PickedItems(string prefix = "bot-istenmeyen-") => _prefix = prefix;

    public IReadOnlySet<(int Slot, int Vnum)> Picked => _picked;

    /// <summary>Set when what the bot picked changed (to be saved).</summary>
    public bool Changed { get; set; }

    /// <summary>
    /// A new bag read. <paramref name="botRunning"/>: items coming in now are the bot's. The first read
    /// (or after a different character) only drops remembered items no longer there.
    /// </summary>
    public void Update(IReadOnlyList<InventoryItem> inventory, bool botRunning, Func<int, bool>? wanted = null) =>
        Update(inventory, botRunning, wanted == null ? null : (Func<InventoryItem, bool>)(i => wanted(i.Vnum)));

    /// <summary>Items that came into the bag at the last read while the bot ran (not moved ones).</summary>
    public IReadOnlyList<InventoryItem> CameIn { get; private set; } = [];

    /// <summary>How many more of each item the bag holds than at the last read, while the bot ran
    /// (a new stack or a stack grown; items only moved don't count).</summary>
    public IReadOnlyList<(int Vnum, int Count)> Gained { get; private set; } = [];

    public void Update(IReadOnlyList<InventoryItem> inventory, bool botRunning, Func<InventoryItem, bool>? wanted)
    {
        CameIn = [];
        Gained = [];
        // The very list of the last read (memory gives the same one on while the bag doesn't change): nothing came or went.
        if (_last != null && ReferenceEquals(inventory, _lastList))
            return;
        _lastList = null;
        var bag = inventory.Where(i => i.Slot >= CharacterProgress.FirstBagSlot && i.Count > 0)
            .GroupBy(i => (i.Slot, i.Vnum)).ToDictionary(g => g.Key, g => g.Sum(i => i.Count));
        // An empty bag while the bot's items are remembered: a read that failed (loading, character select) —
        // believed only when it stays so.
        if (bag.Count == 0 && _picked.Count > 0 && !Believed())
            return;
        if (_last == null)
        {
            // The first read: what the bot picked before and is still there is kept; a bag read much smaller than
            // what is remembered is waited on (a partial read right after starting).
            if (_picked.Count(k => !bag.ContainsKey(k)) > DropLimit && !Believed())
                return;
            _shrunkSince = null;
            _last = bag;
            _lastList = inventory;
            if (_picked.RemoveWhere(k => !bag.ContainsKey(k)) > 0)
                Changed = true;
            return;
        }
        // Many items gone at once: maybe a bad read; believed when it stays so.
        if (bag.Count < _last.Count - DropLimit && !Believed())
            return;
        _shrunkSince = null;

        var bySlot = inventory.Where(i => i.Slot >= CharacterProgress.FirstBagSlot).GroupBy(i => i.Slot).ToDictionary(g => g.Key, g => g.First());
        var cameIn = new List<InventoryItem>();
        foreach (var group in bag.Keys.Concat(_last.Keys).Select(k => k.Vnum).Distinct().ToList())
        {
            var came = bag.Keys.Where(k => k.Vnum == group && !_last.ContainsKey(k)).OrderBy(k => k.Slot).ToList();
            var gone = _last.Keys.Where(k => k.Vnum == group && !bag.ContainsKey(k)).OrderBy(k => k.Slot).ToList();
            for (int i = 0; i < came.Count; i++)
            {
                // Moved from a slot that left: same owner as before. Otherwise new: the bot's while it runs.
                var item = bySlot.GetValueOrDefault(came[i].Slot);
                if (i >= gone.Count && botRunning)
                    cameIn.Add(item);
                bool bots = i < gone.Count ? _picked.Contains(gone[i]) : botRunning && wanted?.Invoke(item) != true;
                if (bots && _picked.Add(came[i]))
                    Changed = true;
            }
            foreach (var key in gone)
                if (_picked.Remove(key))
                    Changed = true;
        }
        if (botRunning)
        {
            var before = _last.GroupBy(kv => kv.Key.Vnum).ToDictionary(g => g.Key, g => g.Sum(kv => kv.Value));
            Gained = [.. bag.GroupBy(kv => kv.Key.Vnum)
                .Select(g => (g.Key, g.Sum(kv => kv.Value) - before.GetValueOrDefault(g.Key)))
                .Where(x => x.Item2 > 0)];
        }
        _last = bag;
        _lastList = inventory;
        CameIn = cameIn;
    }

    private IReadOnlyList<InventoryItem>? _lastList;

    /// <summary>A smaller bag has been read for <see cref="BelieveAfter"/>.</summary>
    private bool Believed()
    {
        _shrunkSince ??= Now();
        return Now() - _shrunkSince.Value >= BelieveAfter;
    }

    /// <summary>The item at this slot is wanted after all (seen: its bonus wasn't read yet the moment it
    /// came in, and it was taken for junk): not the bot's to throw or sell from now on.</summary>
    public void Forget(int slot, int vnum)
    {
        if (_picked.Remove((slot, vnum)))
            Changed = true;
    }

    // ---- the file (per character) ----

    private string FileOf(string character) =>
        Path.Combine(ProfileStore.Directory, _prefix +
                     string.Concat(character.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".json");

    /// <summary>The character is known (or changed): load what the bot picked for it before.</summary>
    public void UseCharacter(string character)
    {
        if (character.Length == 0 || character == _character)
            return;
        _character = character;
        _picked.Clear();
        _last = null;
        _shrunkSince = null;
        Changed = false;
        try
        {
            if (File.Exists(FileOf(character)) &&
                JsonSerializer.Deserialize<int[][]>(File.ReadAllText(FileOf(character))) is { } saved)
                foreach (var pair in saved.Where(p => p.Length == 2))
                    _picked.Add((pair[0], pair[1]));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Config.Trouble.Tell($"{character}: botun aldığı eşyaların listesi okunamadı", ex);
            try { File.Copy(FileOf(character), FileOf(character) + ".bozuk", true); } catch (IOException) { }
        }
    }

    public void Save()
    {
        if (_character.Length == 0 || !Changed)
            return;
        Changed = false;
        try
        {
            System.IO.Directory.CreateDirectory(ProfileStore.Directory);
            Config.Trouble.WriteSafely(FileOf(_character), JsonSerializer.Serialize(_picked.Select(k => new[] { k.Slot, k.Vnum }).ToArray()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not lost: tried again at the next save.
            Changed = true;
            Config.Trouble.Tell($"{_character}: botun aldığı eşyaların listesi kaydedilemedi, tekrar denenecek", ex);
        }
    }
}
