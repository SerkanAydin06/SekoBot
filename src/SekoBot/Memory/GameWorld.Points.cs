namespace SekoBot.Memory;

/// <summary>What points can be put into, in the order the settings number them.</summary>
internal enum StatKind { None = 0, Attack = 1, Hp = 2, Mana = 3, Defence = 4 }

/// <summary>A skill the character can have: its plain name, its level and its "+" in the skill window (null: not shown).</summary>
internal sealed record SkillPointView(int Id, string Name, int Level, Rectangle? Plus = null);

/// <summary>
/// The points left to spend and where they are spent: the stats, each one's "+" in the character window, the button
/// that opens the skill window and the skills' "+" there. <paramref name="Note"/>: what was seen, for the log when a "+" isn't found.
/// </summary>
internal sealed record PointsView(int StatPoints, int SkillPoints, IReadOnlyDictionary<StatKind, int> Stats, IReadOnlyList<SkillPointView> Skills,
    bool CharacterOpen = false, bool SkillsOpen = false, IReadOnlyDictionary<StatKind, Rectangle>? StatPlus = null, Rectangle? OpenSkills = null, string Note = "");

/// <summary>The points left to spend, the character window and the skill window (only ever read).</summary>
internal sealed partial class GameWorldReader
{
    /// <summary>Each stat: its field in charData and its number's text in the character window.</summary>
    private static readonly (StatKind Kind, string Field, string Text)[] StatFields =
    [
        (StatKind.Attack, "attackstat", "saldirikozT"), (StatKind.Hp, "hpstat", "cankozT"),
        (StatKind.Mana, "spstat", "manakozT"), (StatKind.Defence, "defstat", "savunmakozT"),
    ];

    /// <summary>The points and, while their windows are open, the places to click. Null: not in the game or not readable.</summary>
    public PointsView? ReadPoints()
    {
        try
        {
            if (!_located)
                return null;
            long instance = Pointer(_moduleBase + _gameInstance);
            long instanceClass = Pointer(instance + ObjClass);
            if (ClassName(instanceClass) != "m2data_C")
                return null;
            long loader = Pointer(instance + Offset(instanceClass, "m2data_C", "loader"));
            long loaderClass = Pointer(loader + ObjClass);
            long ui = Pointer(instance + Offset(instanceClass, "m2data_C", "uiMain"));
            if (!MemoryReads.IsPointer(loader) || !MemoryReads.IsPointer(ui))
                return null;
            int? Data(string field) => FindPath(loaderClass, "charData." + field) is int at ? Int32(loader + at) : null;
            if (Data("waitstat") is not (>= 0 and < 2000 and var statPoints) || Data("waitskillstat") is not (>= 0 and < 2000 and var skillPoints))
                return null;
            var stats = new Dictionary<StatKind, int>();
            foreach (var (kind, field, _) in StatFields)
                if (Data(field) is int value and >= 0 and < 2000)
                    stats[kind] = value;
            if (stats.Count != StatFields.Length)
                return null;
            var skills = ReadSkillLevels(loader, loaderClass);

            long uiClass = Pointer(ui + ObjClass);
            long Window(string field, string type)
            {
                long window = FindPath(uiClass, field) is int at ? Pointer(ui + at) : 0;
                // Closed windows can stay "visible" without a panel around them (see ReadWindows).
                return MemoryReads.IsPointer(window) && ClassName(Pointer(window + ObjClass)) == type && Showing(window)
                    && MemoryReads.IsPointer(Pointer(window + Offset(Pointer(window + ObjClass), "Widget", "slot"))) ? window : 0;
            }
            long character = Window("Character", "character_C"), skillWindow = Window("skills", "skills_C");
            Dictionary<StatKind, Rectangle>? plus = null;
            Rectangle? opens = null;
            string note = "";
            if (character != 0)
                (plus, opens, note) = StatButtons(character, stats);
            if (skillWindow != 0)
                skills = SkillButtons(skillWindow, skills);
            return new PointsView(statPoints, skillPoints, stats, skills, character != 0, skillWindow != 0, plus, opens, note);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private (Dictionary<StatKind, Rectangle> Plus, Rectangle? Opens, string Note) StatButtons(long window, Dictionary<StatKind, int> stats)
    {
        long cls = Pointer(window + ObjClass);
        if (!_widgetFields.TryGetValue(cls, out var fields))
            _widgetFields[cls] = fields = ObjectFields(cls);
        var buttons = new List<Rectangle>();
        var numbers = new List<(int Number, Rectangle At)>();
        Rectangle? opens = null;
        foreach (var (name, offset) in fields)
        {
            if (name.EndsWith('T') || name.StartsWith("TextBlock", StringComparison.Ordinal))
            {
                long block = Pointer(window + offset);
                if (Showing(block) && ClassName(Pointer(block + ObjClass)) == "TextBlock" && LeadingNumber(WidgetText(block)) is int number && DrawnAt(block) is { } place)
                    numbers.Add((number, place));
                continue;
            }
            bool raises = name.StartsWith("arti", StringComparison.Ordinal);
            if (!raises && name != "skillBut")
                continue;
            long widget = Pointer(window + offset);
            if (!Showing(widget) || DrawnAt(widget) is not { Width: > 4, Height: > 4 } r)
                continue;
            if (raises)
                buttons.Add(r);
            else
                opens = r;
        }
        var texts = new Dictionary<StatKind, Rectangle>();
        var seen = new List<string>();
        foreach (var (kind, _, field) in StatFields)
        {
            long text = FindPath(cls, field) is int at ? Pointer(window + at) : 0;
            if (!Showing(text) || DrawnAt(text) is not { } r)
                continue;
            string words = WidgetText(text);
            seen.Add($"{kind}={words}@{r.X},{r.Y},{r.Width}x{r.Height}");
            texts[kind] = r;
        }
        seen.Add("sayılar: " + string.Join(" ", numbers.Select(n => $"{n.Number}@{n.At.X},{n.At.Y}")));
        seen.Add("artı: " + string.Join(" ", buttons.Select(b => $"{b.X},{b.Y},{b.Width}x{b.Height}")));
        return (Trusted(MatchRows(texts, buttons), stats, numbers), opens, string.Join(" · ", seen));
    }

    /// <summary>The number a text begins with ("31 (+5)": 31); null: none.</summary>
    internal static int? LeadingNumber(string text)
    {
        string digits = new([.. text.Trim().TakeWhile(char.IsAsciiDigit)]);
        return int.TryParse(digits, out int n) ? n : null;
    }

    /// <summary>Each text's button: the nearest one drawn on the same line. A button two texts would share belongs to neither.</summary>
    internal static Dictionary<StatKind, Rectangle> MatchRows(IReadOnlyDictionary<StatKind, Rectangle> texts, IReadOnlyList<Rectangle> buttons)
    {
        var found = new Dictionary<StatKind, Rectangle>();
        foreach (var (kind, text) in texts)
        {
            double middle = text.Y + text.Height / 2.0;
            var row = buttons.Where(b => Math.Abs(b.Y + b.Height / 2.0 - middle) <= Math.Min(b.Height, text.Height) / 2.0)
                .OrderBy(b => Math.Abs(b.X + b.Width / 2.0 - (text.X + text.Width / 2.0))).ToList();
            if (row.Count > 0)
                found[kind] = row[0];
        }
        foreach (var shared in found.GroupBy(f => f.Value).Where(g => g.Count() > 1).ToList())
            foreach (var (kind, _) in shared.ToList())
                found.Remove(kind);
        return found;
    }

    /// <summary>
    /// The buttons without those the window's own numbers speak against: a stat's points (when no other stat has as many) written
    /// beside another stat's "+" and not beside its own. The text a button is found by shows something else ("0" for every stat
    /// of a character with 30 in one; seen in the game, 2027-01-01), so it can't be compared itself.
    /// </summary>
    internal static Dictionary<StatKind, Rectangle> Trusted(Dictionary<StatKind, Rectangle> plus, IReadOnlyDictionary<StatKind, int> stats, IReadOnlyList<(int Number, Rectangle At)> numbers)
    {
        static bool Beside(Rectangle text, Rectangle button) => Math.Abs(text.Y + text.Height / 2.0 - button.Y - button.Height / 2.0) <= Math.Min(text.Height, button.Height) / 2.0;
        return plus.Where(own =>
        {
            int points = stats.GetValueOrDefault(own.Key);
            if (points == 0 || stats.Count(s => s.Value == points) > 1)
                return true;
            var written = numbers.Where(n => n.Number == points).ToList();
            return written.Any(n => Beside(n.At, own.Value)) || !written.Any(n => plus.Any(other => other.Key != own.Key && Beside(n.At, other.Value)));
        }).ToDictionary(p => p.Key, p => p.Value);
    }

    /// <summary>A TextBlock's words (an FText: its data keeps the string at +0x28, seen in the game); empty when not readable.</summary>
    private string WidgetText(long block)
    {
        long text = Pointer(block + Offset(Pointer(block + ObjClass), "TextBlock", "Text"));
        return MemoryReads.IsPointer(text) ? ReadFString(text + 0x28, 64).Trim() : "";
    }

    private List<SkillPointView> SkillButtons(long window, List<SkillPointView> skills)
    {
        long cls = Pointer(window + ObjClass);
        if (!_widgetFields.TryGetValue(cls, out var fields))
            _widgetFields[cls] = fields = ObjectFields(cls);
        var plus = new Dictionary<int, Rectangle>();
        foreach (var (name, offset) in fields)
        {
            if (!name.StartsWith("slot", StringComparison.Ordinal))
                continue;
            long slot = Pointer(window + offset);
            long slotClass = Pointer(slot + ObjClass);
            if (!Showing(slot) || ClassName(slotClass) != "slot_C" || FindPath(slotClass, "skillId") is not int idAt || FindPath(slotClass, "arti") is not int plusAt)
                continue;
            long button = Pointer(slot + plusAt);
            if (Int32(slot + idAt) is int id and > 0 && Showing(button) && DrawnAt(button) is { Width: > 4, Height: > 4 } r)
                plus.TryAdd(id, r);
        }
        return [.. skills.Select(s => plus.TryGetValue(s.Id, out var r) ? s with { Plus = r } : s)];
    }

    /// <summary>Every skill of loader.playerSkills with its level, those not learned yet (level 0) too; named as in its first grade.</summary>
    private List<SkillPointView> ReadSkillLevels(long loader, long loaderClass)
    {
        var skills = new List<SkillPointView>();
        long map = loader + Offset(loaderClass, "loader", "playerSkills");
        foreach (long value in SkillValues(map))
        {
            int id = Int32(value) ?? 0, level = Int32(value + 0x68) ?? -1;
            long names = Pointer(value + 0x8);
            if (id <= 0 || level is < 0 or > 200 || !MemoryReads.IsPointer(names) || (Int32(value + 0x10) ?? 0) <= 0)
                continue;
            string name = ReadFString(names, 64).Trim();
            if (name.Length > 0)
                skills.Add(new SkillPointView(id, name, level));
        }
        return skills;
    }

    /// <summary>Where the used elements of the skill map (TMap: a sparse array with a bit per used element) lie.</summary>
    private IEnumerable<long> SkillValues(long map, int stride = SkillStride)
    {
        long data = Pointer(map);
        int count = Int32(map + 8) ?? 0;
        if (!MemoryReads.IsPointer(data) || count is <= 0 or > 200)
            yield break;
        var bits = new byte[(Math.Max(count, 128) + 7) / 8];
        long bitsAt = (Int32(map + 0x2C) ?? 0) > 128 ? Pointer(map + 0x20) : map + 0x10;
        if (!MemoryReads.IsPointer(bitsAt) || !_memory.Read(bitsAt, bits, (count + 7) / 8))
            yield break;
        for (int i = 0; i < count; i++)
            if ((bits[i / 8] & (1 << (i % 8))) != 0)
                yield return data + (long)i * stride + SkillValue;
    }
}
