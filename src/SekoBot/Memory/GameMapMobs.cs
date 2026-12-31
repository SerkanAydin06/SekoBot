namespace SekoBot.Memory;

/// <summary>A mob in the game's own list of the whole map.</summary>
/// <param name="Id">Its number on the map (the list's key).</param>
/// <param name="Vnum">Its kind.</param>
/// <param name="Body">Where it stands when the game draws it (it is near us); null for one far away.</param>
internal readonly record struct MapMob(int Id, int Vnum, double X, double Y, Vec3? Body);

/// <summary>
/// The mobs and Metin stones of the whole map (gameManager.mobs / .metins, TMap&lt;int, xmob&gt;, the same struct as the
/// shops of the market; seen 2027-01-01 on c2: 2914 mobs, of which the game drew 134 around the character). Whether a
/// far one's place is where it stands now or where it was put isn't known yet: see <see cref="Bot.MapCensus"/>. Only ever reads.
/// </summary>
internal sealed partial class GameWorldReader
{
    private const int MoverKind = 0xC;

    /// <summary>Every mob the game knows on this map; null when it can't be read.</summary>
    public List<MapMob>? ReadMapMobs() => ReadMovers("mobs");

    /// <summary>Every Metin stone the game knows on this map; null when it can't be read.</summary>
    public List<MapMob>? ReadMapMetins() => ReadMovers("metins");

    private List<MapMob>? ReadMovers(string field)
    {
        try
        {
            if (!_located)
                return null;
            long instance = Pointer(_moduleBase + _gameInstance);
            long instanceClass = Pointer(instance + ObjClass);
            if (ClassName(instanceClass) != "m2data_C")
                return null;
            long gm = Pointer(instance + Offset(instanceClass, "m2data_C", "gm"));
            if (!MemoryReads.IsPointer(gm))
                return null;
            int offset = Offset(Pointer(gm + ObjClass), "gameManager", field);
            if (offset <= 0)
                return null; // not in this build of the game
            long map = gm + offset;
            int count = Int32(map + 8) ?? -1;
            if (count == 0)
                return [];
            long data = Pointer(map);
            if (!MemoryReads.IsPointer(data) || count is < 0 or > 50_000)
                return null;
            int maxBits = Int32(map + 0x2C) ?? 0;
            long bitsAt = maxBits > 128 ? Pointer(map + 0x20) : map + 0x10;
            var bits = new byte[(count + 7) / 8];
            var elements = new byte[count * ShopStride];
            if (!MemoryReads.IsPointer(bitsAt) || !_memory.Read(bitsAt, bits, bits.Length) || !_memory.Read(data, elements, elements.Length))
                return null;
            var all = new List<MapMob>(count);
            for (int i = 0; i < count; i++)
            {
                if ((bits[i / 8] & (1 << (i % 8))) == 0)
                    continue;
                int at = i * ShopStride;
                int id = BitConverter.ToInt32(elements, at), kind = BitConverter.ToInt32(elements, at + ShopValue + MoverKind);
                double x = BitConverter.ToSingle(elements, at + ShopValue + ShopX), y = BitConverter.ToSingle(elements, at + ShopValue + ShopY);
                if (id <= 0 || !double.IsFinite(x) || !double.IsFinite(y) || Math.Abs(x) > 1e7 || Math.Abs(y) > 1e7)
                    continue;
                long mover = BitConverter.ToInt64(elements, at + ShopValue + ShopMover);
                Vec3? body = MemoryReads.IsPointer(mover) && Pointer(mover + ActorRoot) is long root && MemoryReads.IsPointer(root)
                    && TryVec3(root + ComponentWorldLocation, out var p) ? p : null;
                all.Add(new MapMob(id, kind, x, y, body));
            }
            return all;
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            return null; // the list changed while it was read: the next look has it
        }
    }

    /// <summary>
    /// The game's "botter" window (m2data_C.botter, empty while closed): the object when it shows, 0 when not. What it asks
    /// was never seen; by its name it is about bots, so it is the user's to answer.
    /// </summary>
    private long ReadBotCheck(long instance, long instanceClass)
    {
        int offset = Offset(instanceClass, "m2data_C", "botter");
        long widget = offset > 0 ? Pointer(instance + offset) : 0;
        if (!MemoryReads.IsPointer(widget))
            return 0;
        long cls = Pointer(widget + ObjClass);
        return ClassName(cls) == "botter_C" && Byte(widget + Offset(cls, "Widget", "Visibility")) is byte shown and not (1 or 2) ? widget : 0;
    }

    /// <summary>A boss by the game's mob table ("rank": 4 BOSS, 5 KING as a number or a word).</summary>
    internal static bool IsBossRank(string rank)
    {
        rank = rank.Trim();
        return int.TryParse(rank, out int number) ? number is 4 or 5 : rank.ToUpperInvariant() is "BOSS" or "KING";
    }
}
