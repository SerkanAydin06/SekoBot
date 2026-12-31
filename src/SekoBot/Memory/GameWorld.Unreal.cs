using System.Text;

namespace SekoBot.Memory;

/// <summary>Finding the two fixed places after a game update, Unreal's type information (names, fields, offsets) and plain reads.</summary>
internal sealed partial class GameWorldReader
{
    // ── Finding the two fixed places ──

    /// <summary>Checks the name table and the game instance pointer; searches the exe for them when
    /// they don't fit (after a game update). Searching is slow, so not more often than every 15 s.</summary>
    private bool Locate()
    {
        if (_located)
            return true;
        if (IsNamePool(_moduleBase + _namePool) && IsGameInstancePointer(_moduleBase + _gameInstance))
            return _located = true;
        if (DateTime.UtcNow < _locateAfter)
            return false;
        _locateAfter = DateTime.UtcNow.AddSeconds(15);
        if (_moduleSize <= 0)
        {
            Status = "Oyun belleğinde başlangıç noktası bulunamadı";
            return false;
        }
        Status = "Oyun güncellenmiş olabilir; bellekte adresler aranıyor…";
        if (!IsNamePool(_moduleBase + _namePool))
        {
            if (Search(IsNamePoolCandidate) is not long pool)
            {
                Status = "Oyunun isim tablosu bulunamadı (oyun güncellenmiş; yeni PARDUS sürümü gerekebilir)";
                return false;
            }
            _namePool = pool - 0x10; // the found slot is the first block pointer
            _names.Clear();
            _classNames.Clear();
            _offsets.Clear();
            Searched = true;
        }
        if (!IsGameInstancePointer(_moduleBase + _gameInstance))
        {
            if (Search(IsGameInstancePointer) is not long instance)
            {
                Status = "Oyun verisi bulunamadı (karakterle oyuna girdin mi?)";
                return false;
            }
            _gameInstance = instance;
            Searched = true;
        }
        return _located = true;
    }

    private bool IsNamePoolCandidate(long address) => IsNamePool(address - 0x10);

    /// <summary>The first two names of every Unreal name table are "None" and "ByteProperty".</summary>
    private bool IsNamePool(long pool)
    {
        long block = Pointer(pool + 0x10);
        var bytes = new byte[2 + 4 + 2 + 12];
        if (!MemoryReads.IsPointer(block) || !_memory.Read(block, bytes, bytes.Length))
            return false;
        return BitConverter.ToUInt16(bytes, 0) >> 6 == 4 && Encoding.ASCII.GetString(bytes, 2, 4) == "None" &&
               BitConverter.ToUInt16(bytes, 6) >> 6 == 12 && Encoding.ASCII.GetString(bytes, 8, 12) == "ByteProperty";
    }

    /// <summary>A pointer to the game's own data (an m2data_C) — not to the class' empty template
    /// ("Default__m2data_C"): seen 2026-11-21, two SekoBots of six found that one first and saw no world.</summary>
    private bool IsGameInstancePointer(long address)
    {
        long instance = Pointer(address);
        return MemoryReads.IsPointer(instance) && ClassName(Pointer(instance + ObjClass)) == "m2data_C" &&
               !(Int32(instance + ObjName) is int name && Name(name).StartsWith("Default__", StringComparison.Ordinal));
    }

    /// <summary>Goes through every pointer-sized slot of the exe; returns the offset of the first one that passes.</summary>
    private long? Search(Func<long, bool> test)
    {
        const int chunk = 0x10000;
        var data = new byte[chunk];
        for (long offset = 0; offset < _moduleSize; offset += chunk)
        {
            int size = (int)Math.Min(chunk, _moduleSize - offset);
            if (!_memory.Read(_moduleBase + offset, data, size))
                continue;
            for (int i = 0; i + 8 <= size; i += 8)
            {
                long value = BitConverter.ToInt64(data, i);
                // Only pointers to the heap, never into the exe itself.
                if (!MemoryReads.IsPointer(value) || value >= _moduleBase && value < _moduleBase + _moduleSize)
                    continue;
                if (test(_moduleBase + offset + i))
                    return offset + i;
            }
        }
        return null;
    }

    // ── Unreal type information ──

    /// <summary>Where a field of a game class is, from the class' own field list (fallback: the tested build).</summary>
    private int Offset(long cls, string className, string field)
    {
        if (_offsets.TryGetValue((cls, field), out int offset))
            return offset;
        offset = FindPath(cls, field) ?? Fields.First(f => f.Class == className && f.Field == field).Fallback;
        _offsets[(cls, field)] = offset;
        return offset;
    }

    /// <summary>"a.b": field b of the struct field a.</summary>
    private int? FindPath(long cls, string path)
    {
        int total = 0;
        long type = cls;
        foreach (string part in path.Split('.'))
        {
            if (FindProperty(type, part) is not (int offset, long property))
                return null;
            total += offset;
            type = Pointer(property + StructPropertyType);
        }
        return total;
    }

    private (int Offset, long Property)? FindProperty(long cls, string field)
    {
        for (int depth = 0; depth < 8 && MemoryReads.IsPointer(cls); depth++, cls = Pointer(cls + StructSuper))
        {
            long property = Pointer(cls + StructProperties);
            for (int i = 0; i < 2000 && MemoryReads.IsPointer(property); i++, property = Pointer(property + FieldNext))
                if (Int32(property + FieldName) is int name && Name(name) == field)
                    return Int32(property + PropertyOffset) is int o and >= 0 and < 0x100000 ? (o, property) : null;
        }
        return null;
    }

    private string ClassName(long cls)
    {
        if (!MemoryReads.IsPointer(cls))
            return "";
        if (!_classNames.TryGetValue(cls, out string? name))
            _classNames[cls] = name = Int32(cls + ObjName) is int index ? Name(index) : "";
        return name;
    }

    /// <summary>An FName's text (FNamePool entry: 2-byte header with the length, then the characters).</summary>
    internal string Name(int index)
    {
        if (_names.TryGetValue(index, out string? text))
            return text;
        text = "";
        long block = Pointer(_moduleBase + _namePool + 0x10 + 8L * ((uint)index >> 16));
        if (MemoryReads.IsPointer(block))
        {
            long entry = block + 2L * (index & 0xFFFF);
            if (_memory.Read(entry, _buffer, 2))
            {
                int header = BitConverter.ToUInt16(_buffer, 0);
                bool wide = (header & 1) != 0;
                int length = header >> 6;
                int bytes = wide ? length * 2 : length;
                if (length is > 0 and <= 1024)
                {
                    var data = new byte[bytes];
                    if (_memory.Read(entry + 2, data, bytes))
                        text = wide ? Encoding.Unicode.GetString(data) : Encoding.Latin1.GetString(data);
                }
            }
        }
        _names[index] = text;
        return text;
    }

    // ── Plain reads ──

    private long Pointer(long address) => _memory.TryReadInt64(address, out long value) ? value : 0;

    private int? Int32(long address) => _memory.Read(address, _buffer, 4) ? BitConverter.ToInt32(_buffer, 0) : null;

    private byte? Byte(long address) => _memory.Read(address, _buffer, 1) ? _buffer[0] : null;

    private double? Float(long address) =>
        _memory.Read(address, _buffer, 4) && BitConverter.ToSingle(_buffer, 0) is float f && float.IsFinite(f) ? f : null;

    /// <summary>Three floats that look like a world position.</summary>
    private bool TryVec3(long address, out Vec3 value)
    {
        value = default;
        if (!_memory.Read(address, _buffer, 12))
            return false;
        float x = BitConverter.ToSingle(_buffer, 0), y = BitConverter.ToSingle(_buffer, 4), z = BitConverter.ToSingle(_buffer, 8);
        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z) ||
            Math.Abs(x) > 1e7 || Math.Abs(y) > 1e7 || Math.Abs(z) > 1e7)
            return false;
        value = new Vec3(x, y, z);
        return true;
    }

    /// <summary>An Unreal FString (pointer to UTF-16 text, length with the closing zero).</summary>
    /// <summary>Where each of the game's texts is (number → its FString), read once; null until read.</summary>
    private Dictionary<int, long>? _texts;
    private (long Data, int Count) _textsAt;
    private const int TextEntrySize = 32; // TSetElement<TPair<int, FString>>: key, pad, FString (16), hash next / index

    /// <summary>A message as the game shows it: its own "SYSTEM" messages are text numbers (see <see cref="GameTexts"/>).</summary>
    private string Said(string raw) => GameTexts.Decode(raw, GameText);

    /// <summary>One of the game's texts by its number (m2data.Locale); null when there is none.</summary>
    private string? GameText(int id)
    {
        long instance = Pointer(_moduleBase + _gameInstance);
        long map = instance + Offset(Pointer(instance + ObjClass), "m2data_C", "Locale");
        long data = Pointer(map);
        int count = Int32(map + 8) ?? 0;
        // Read while the game was still loading its texts, the list was short or has moved since: read again.
        if (_texts == null || _textsAt != (data, count))
        {
            var texts = new Dictionary<int, long>();
            if (MemoryReads.IsPointer(data) && count is > 0 and < 100_000)
            {
                var bytes = new byte[count * TextEntrySize];
                if (_memory.Read(data, bytes, bytes.Length))
                    for (int i = 0; i < count; i++)
                        texts.TryAdd(BitConverter.ToInt32(bytes, i * TextEntrySize), data + (long)i * TextEntrySize + 8);
            }
            if (texts.Count == 0)
                return null; // not read yet (loading): tried again next time
            _texts = texts;
            _textsAt = (data, count);
        }
        return _texts.TryGetValue(id, out long at) ? ReadFString(at, 400) is { Length: > 0 } text ? text : null : null;
    }

    private string ReadFString(long address, int maxLength)
    {
        long text = Pointer(address);
        int length = Int32(address + 8) ?? 0;
        if (!MemoryReads.IsPointer(text) || length <= 1 || length > maxLength)
            return "";
        var data = new byte[(length - 1) * 2];
        if (!_memory.Read(text, data, data.Length))
            return "";
        // A text ends at its first zero: one read while the game was replacing it had other memory behind it
        // (2026-12-20 08:45 Telegram: "SYSTEM" + 30 broken letters).
        string read = Encoding.Unicode.GetString(data);
        int end = read.IndexOf('\0');
        return end < 0 ? read : read[..end];
    }
}
