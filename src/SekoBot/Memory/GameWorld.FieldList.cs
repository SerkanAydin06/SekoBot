using System.Globalization;
using System.Text;

namespace SekoBot.Memory;

/// <summary>
/// What the game keeps that PARDUS doesn't read yet: the names and kinds of all fields of the game's classes, from Unreal's
/// own type information, and the numbers that stand in them for our character and one mob. Texts are never read (account,
/// chat, server), only that there is a text field. Only ever reads.
/// </summary>
internal sealed partial class GameWorldReader
{
    /// <summary>FProperty: the kind's details (array item, struct, class: +0x78; a map's value: +0x80), a bool's byte and bit.</summary>
    private const int PropertyInner = 0x78, MapValue = 0x80, BoolByte = 0x79, BoolMask = 0x7B;
    private const int MostClasses = 3000;
    /// <summary>Unreal's own classes: well known, and they lead to the whole engine.</summary>
    private static readonly HashSet<string> EngineClasses =
    [
        "Object", "Actor", "Pawn", "Character", "Controller", "PlayerController", "GameInstance", "World", "Level", "Widget", "UserWidget",
        "PanelWidget", "ActorComponent", "SceneComponent", "PrimitiveComponent", "MeshComponent", "SkeletalMeshComponent", "StaticMesh",
        "SkeletalMesh", "Material", "MaterialInterface", "Texture", "Texture2D", "AnimInstance", "SoundBase", "ParticleSystem",
    ];
    /// <summary>Fields whose numbers aren't written down either.</summary>
    private static readonly string[] Private = ["pass", "token", "mac", "hwid", "playerid", "account", "session", "key"];

    private sealed record Field(string Name, string Kind, int Offset, long Property);

    private List<Field> FieldsOf(long type)
    {
        var fields = new List<Field>();
        long property = Pointer(type + StructProperties);
        for (int i = 0; i < 2000 && MemoryReads.IsPointer(property); i++, property = Pointer(property + FieldNext))
            if (Int32(property + FieldName) is int name && Int32(property + PropertyOffset) is int offset)
                fields.Add(new Field(Name(name), KindOf(property), offset, property));
        return fields;
    }

    private string KindOf(long property) => Int32(Pointer(property + FieldClass)) is int kind ? Name(kind).Replace("Property", "", StringComparison.Ordinal) : "";

    /// <summary>"Int", "Struct charData", "[Object NPC]", "{Int: Struct mob}".</summary>
    private string Described(string kind, long property)
    {
        string Inner(int at) => Pointer(property + at) is var inner && MemoryReads.IsPointer(inner) ? Described(KindOf(inner), inner) : "?";
        return kind switch
        {
            "Object" or "Struct" or "Class" => $"{kind} {ClassName(Pointer(property + PropertyInner))}",
            "Array" or "Set" => $"[{Inner(PropertyInner)}]",
            "Map" => $"{{{Inner(PropertyInner)}: {Inner(MapValue)}}}",
            _ => kind,
        };
    }

    /// <summary>The classes and structs a field leads to.</summary>
    private IEnumerable<long> LeadsTo(string kind, long property)
    {
        if (kind is "Object" or "Struct" or "Class")
            yield return Pointer(property + PropertyInner);
        else if (kind is "Array" or "Set" or "Map")
            foreach (int at in kind == "Map" ? new[] { PropertyInner, MapValue } : [PropertyInner])
                if (Pointer(property + at) is var inner && MemoryReads.IsPointer(inner))
                    foreach (long type in LeadsTo(KindOf(inner), inner))
                        yield return type;
    }

    /// <summary>Every class reached from the game's own data, one line a field; null when the game isn't in the world.</summary>
    /// <param name="rest">Called now and then: a pause, so the computer isn't kept busy.</param>
    internal List<string>? FieldList(Action? rest = null)
    {
        if (!Locate() || Pointer(_moduleBase + _gameInstance) is var instance && !MemoryReads.IsPointer(instance))
            return null;
        var lines = new List<string>();
        var seen = new HashSet<long>();
        var next = new Queue<long>([Pointer(instance + ObjClass)]);
        while (next.TryDequeue(out long type) && seen.Count < MostClasses)
        {
            if (!MemoryReads.IsPointer(type) || !seen.Add(type))
                continue;
            string name = ClassName(type);
            if (name.Length == 0 || EngineClasses.Contains(name))
                continue;
            long super = Pointer(type + StructSuper);
            next.Enqueue(super);
            lines.Add($"{name} : {ClassName(super)}");
            foreach (var field in FieldsOf(type))
            {
                lines.Add($"  0x{field.Offset:X} {field.Name} ({Described(field.Kind, field.Property)})");
                foreach (long to in LeadsTo(field.Kind, field.Property))
                    next.Enqueue(to);
            }
            if (seen.Count % 20 == 0)
                rest?.Invoke();
        }
        return lines;
    }

    /// <summary>The numbers in our character, its data, the game manager and the nearest living mob: "where.field" → number.</summary>
    internal Dictionary<string, string>? FieldNumbers()
    {
        if (!Locate())
            return null;
        long instance = Pointer(_moduleBase + _gameInstance), instanceClass = Pointer(instance + ObjClass);
        long gm = Pointer(instance + Offset(instanceClass, "m2data_C", "gm")), loader = Pointer(instance + Offset(instanceClass, "m2data_C", "loader"));
        if (!MemoryReads.IsPointer(gm))
            return null;
        long gmClass = Pointer(gm + ObjClass);
        var numbers = new Dictionary<string, string>();
        Numbers(numbers, "gameManager", gm, gmClass, 0);
        long pawn = Pointer(gm + Offset(gmClass, "gameManager", "Player"));
        if (MemoryReads.IsPointer(pawn))
            Numbers(numbers, "karakter", pawn, Pointer(pawn + ObjClass), 0);
        if (MemoryReads.IsPointer(loader) && FindProperty(Pointer(loader + ObjClass), "charData") is var (at, property))
            Numbers(numbers, "charData", loader + at, Pointer(property + StructPropertyType), 1);
        if (TryVec3(gm + Offset(gmClass, "gameManager", "playerPos"), out var me) && TryActors(Pointer(gm + ObjOuter), out long[] actors)
            && NearestMob(actors, me) is long mob)
            Numbers(numbers, "mob", mob, Pointer(mob + ObjClass), 0);
        return numbers;
    }

    private long? NearestMob(long[] actors, Vec3 me) => actors
        .Where(a => MemoryReads.IsPointer(a) && ClassName(Pointer(a + ObjClass)) == "NPC")
        .Select(a => (Actor: a, Mob: ReadNpc(a, Pointer(a + ObjClass)) as WorldMob))
        .Where(x => x.Mob is { IsMetin: false })
        .OrderBy(x => x.Mob!.Position.DistanceXY(me)).Select(x => (long?)x.Actor).FirstOrDefault();

    private void Numbers(Dictionary<string, string> into, string where, long at, long type, int depth)
    {
        for (int up = 0; up < 6 && MemoryReads.IsPointer(type) && !EngineClasses.Contains(ClassName(type)); up++, type = Pointer(type + StructSuper))
            foreach (var f in FieldsOf(type))
            {
                string name = $"{where}.{f.Name}";
                if (Private.Any(p => f.Name.Contains(p, StringComparison.OrdinalIgnoreCase)))
                    continue;
                if (f.Kind == "Struct" && depth < 2)
                    Numbers(into, name, at + f.Offset, Pointer(f.Property + StructPropertyType), depth + 1);
                else if (NumberAt(f, at + f.Offset) is string number)
                    into.TryAdd(name, number);
            }
    }

    private string? NumberAt(Field f, long at) => f.Kind switch
    {
        "Int" or "UInt32" => Int32(at)?.ToString(CultureInfo.InvariantCulture),
        "Int64" or "UInt64" => _memory.TryReadInt64(at, out long big) ? big.ToString(CultureInfo.InvariantCulture) : null,
        "Float" => Float(at)?.ToString("0.###", CultureInfo.InvariantCulture),
        "Byte" or "Enum" or "Int8" => Byte(at)?.ToString(CultureInfo.InvariantCulture),
        "Bool" => Byte(at + (Byte(f.Property + BoolByte) ?? 0)) is byte b && Byte(f.Property + BoolMask) is byte mask ? (b & mask) != 0 ? "evet" : "hayır" : null,
        "Array" or "Map" or "Set" => Int32(at + 8) is int count ? $"{count} öğe" : null,
        "Object" => Pointer(at) is var to && MemoryReads.IsPointer(to) ? "→ " + ClassName(Pointer(to + ObjClass)) : "boş",
        _ => null,
    };

    /// <summary>The whole list as a file: each look's numbers side by side, then the classes.</summary>
    internal static string FieldReport(string head, IReadOnlyList<Dictionary<string, string>> looks, IReadOnlyList<string> classes)
    {
        var text = new StringBuilder(head).Append("\n\n== DEĞERLER ==\n");
        foreach (string name in looks.SelectMany(l => l.Keys).Distinct())
            text.Append(name).Append(" = ").AppendJoin(" | ", looks.Select(l => l.GetValueOrDefault(name, "-"))).Append('\n');
        return text.Append("\n== SINIFLAR ==\n").AppendJoin('\n', classes).Append('\n').ToString();
    }

    /// <summary>The game's build, as far as the exe's size tells it.</summary>
    internal long BuildSize => _moduleSize;
}
