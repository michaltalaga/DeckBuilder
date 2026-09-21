 using System.Buffers.Binary;
using System.Text;
using static DeckBuilder.ArenaReader.Mono.MonoOffsets;

namespace DeckBuilder.ArenaReader.Mono;

/// <summary>A field of a class; instance field offsets count from the start of the object.</summary>
internal readonly record struct MonoField(string Name, int Offset, bool IsStatic);

/// <summary>
/// Reads the Mono runtime of a Unity game from outside the process: the root domain, its assemblies, classes and
/// their fields, static data, objects and dictionaries. Nothing is ever written to the process.
/// </summary>
internal sealed class MonoRuntime
{
    private const int MaxFields = 1024;
    private const int MaxDictionaryBytes = 64 * 1024 * 1024;

    private readonly MonoMemory _memory;
    private readonly long _domain;
    private readonly Dictionary<long, List<MonoField>> _fields = new();

    private MonoRuntime(MonoMemory memory, long domain)
    {
        _memory = memory;
        _domain = domain;
    }

    /// <summary>The runtime whose module (mono-2.0-bdwgc.dll) is loaded at <paramref name="module"/>; null until Mono has created its root domain.</summary>
    public static MonoRuntime? Attach(IProcessMemory process, long module)
    {
        var memory = new MonoMemory(process);
        var function = PeExports.Find(memory, module, "mono_get_root_domain");
        // The function is "mov rax, [rip + disp32]; ret": the root domain is the global it loads.
        ReadOnlySpan<byte> movRaxRip = [0x48, 0x8B, 0x05];
        var code = memory.Read(function, 16);
        var at = code.AsSpan().IndexOf(movRaxRip);
        if (at < 0) throw new MonoReadException("mono_get_root_domain does not load a global.");
        var global = function + at + 7 + BinaryPrimitives.ReadInt32LittleEndian(code.AsSpan(at + 3));
        var domain = memory.Pointer(global);
        return domain == 0 ? null : new MonoRuntime(memory, domain);
    }

    /// <summary>The image of a loaded assembly; 0 when no assembly of that name is loaded.</summary>
    public long FindImage(string assemblyName)
    {
        var name = Encoding.UTF8.GetBytes(assemblyName);
        var steps = 0;
        for (var node = _memory.Pointer(_domain + DomainAssemblies); node != 0; node = _memory.Pointer(node + 8))
        {
            if (++steps > 100_000) throw new MonoReadException("The assembly list does not end.");
            var assembly = _memory.Pointer(node);
            if (assembly != 0 && _memory.StringIs(_memory.Pointer(assembly + AssemblyName), name))
                return _memory.Pointer(assembly + AssemblyImage);
        }
        return 0;
    }

    /// <summary>A class of an image by namespace ("" for none) and name; 0 when the image has none.</summary>
    public long FindClass(long image, string ns, string name)
    {
        var nameBytes = Encoding.UTF8.GetBytes(name);
        var namespaceBytes = Encoding.UTF8.GetBytes(ns);
        var size = _memory.Int32(image + ImageClassCache + HashTableSize);
        if (size is <= 0 or > 1 << 24) throw new MonoReadException($"Unexpected class cache size {size}.");
        var buckets = _memory.Read(_memory.Pointer(image + ImageClassCache + HashTableTable), size * 8);
        // Name, namespace and the next class of the bucket in one read per class.
        var head = new byte[ClassNextInCache + 8];
        var steps = 0;
        for (var i = 0; i < size; i++)
        {
            for (var klass = BinaryPrimitives.ReadInt64LittleEndian(buckets.AsSpan(i * 8)); klass != 0;
                 klass = BinaryPrimitives.ReadInt64LittleEndian(head.AsSpan(ClassNextInCache)))
            {
                if (++steps > 1 << 24) throw new MonoReadException("The class cache does not end.");
                if (!_memory.TryRead(klass, head)) throw new MonoReadException($"Cannot read the class at 0x{klass:X}.");
                if (_memory.StringIs(BinaryPrimitives.ReadInt64LittleEndian(head.AsSpan(ClassName)), nameBytes)
                    && _memory.StringIs(BinaryPrimitives.ReadInt64LittleEndian(head.AsSpan(ClassNamespace)), namespaceBytes))
                    return klass;
            }
        }
        return 0;
    }

    /// <summary>The class of an object, through its vtable.</summary>
    public long ClassOf(long obj) => _memory.Pointer(_memory.Pointer(obj) + VTableClass);

    public string NameOfClass(long klass) => _memory.String(_memory.Pointer(klass + ClassName));

    /// <summary>Fields declared by the class and its base classes (constants left out), the class's own first.</summary>
    public IReadOnlyList<MonoField> Fields(long klass)
    {
        if (_fields.TryGetValue(klass, out var cached)) return cached;
        var fields = new List<MonoField>();
        var entry = new byte[FieldSize];
        var depth = 0;
        for (var owner = klass; owner != 0; owner = _memory.Pointer(owner + ClassParent))
        {
            if (++depth > 64) throw new MonoReadException("The class hierarchy does not end.");
            var array = _memory.Pointer(owner + ClassFields);
            if (array == 0) continue;
            // Only definitions store a field count. An instantiated generic class has its own copy of the definition's
            // fields, so its array is read until an entry belongs to another class.
            var definition = _memory.Byte(owner + ClassKind) is KindDefinition or KindGenericDefinition;
            var count = definition ? _memory.Int32(owner + ClassFieldCount) : MaxFields;
            if (count is < 0 or > MaxFields) throw new MonoReadException($"Unexpected field count {count}.");
            for (var i = 0; i < count; i++)
            {
                var read = _memory.TryRead(array + (long)i * FieldSize, entry);
                if (!read || BinaryPrimitives.ReadInt64LittleEndian(entry.AsSpan(FieldParent)) != owner)
                {
                    if (definition) throw new MonoReadException($"Field {i} of {NameOfClass(owner)} does not belong to it.");
                    break;
                }
                var attributes = _memory.UInt16(BinaryPrimitives.ReadInt64LittleEndian(entry.AsSpan(FieldType)) + TypeAttributes);
                if ((attributes & FieldLiteral) != 0) continue; // constants have no storage
                fields.Add(new MonoField(
                    _memory.String(BinaryPrimitives.ReadInt64LittleEndian(entry.AsSpan(FieldName))),
                    BinaryPrimitives.ReadInt32LittleEndian(entry.AsSpan(FieldOffset)),
                    (attributes & FieldStatic) != 0));
            }
        }
        _fields[klass] = fields;
        return fields;
    }

    /// <summary>A static reference field in the root domain; 0 when it is null or the class is not initialised yet.</summary>
    public long StaticReference(long klass, string name)
    {
        var field = Field(klass, name, isStatic: true);
        var data = StaticData(klass);
        return data == 0 ? 0 : _memory.Pointer(data + field.Offset);
    }

    /// <summary>A reference field of an object; 0 when it is null.</summary>
    public long Reference(long obj, string name) => _memory.Pointer(obj + Field(ClassOf(obj), name, isStatic: false).Offset);

    /// <summary>Like <see cref="Reference"/>, false when the object's class has no such field.</summary>
    public bool TryReference(long obj, string name, out long value)
    {
        if (TryField(ClassOf(obj), name, isStatic: false, out var field))
        {
            value = _memory.Pointer(obj + field.Offset);
            return true;
        }
        value = 0;
        return false;
    }

    public int Int32(long obj, string name) => _memory.Int32(obj + Field(ClassOf(obj), name, isStatic: false).Offset);

    /// <summary>The live entries of a Dictionary with 32-bit keys and values, such as Dictionary&lt;uint, int&gt;.</summary>
    public Dictionary<int, int> ReadInt32Dictionary(long dictionary)
    {
        var entries = Entries(dictionary, keySize: 4, valueSize: 4);
        var result = new Dictionary<int, int>(entries.Count);
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries.Live(i);
            if (entry.IsEmpty) continue;
            result[BinaryPrimitives.ReadInt32LittleEndian(entry[entries.Key..])] = BinaryPrimitives.ReadInt32LittleEndian(entry[entries.Value..]);
        }
        return result;
    }

    /// <summary>The non-null values of a Dictionary whose values are references.</summary>
    public List<long> ReadReferenceValues(long dictionary)
    {
        var entries = Entries(dictionary, keySize: 0, valueSize: 8);
        var result = new List<long>(entries.Count);
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries.Live(i);
            if (entry.IsEmpty) continue;
            var value = BinaryPrimitives.ReadInt64LittleEndian(entry[entries.Value..]);
            if (value != 0) result.Add(value);
        }
        return result;
    }

    private MonoField Field(long klass, string name, bool isStatic)
        => TryField(klass, name, isStatic, out var field)
            ? field
            : throw new MonoReadException($"{NameOfClass(klass)} has no {(isStatic ? "static " : "")}field {name}.");

    private bool TryField(long klass, string name, bool isStatic, out MonoField field)
    {
        foreach (var candidate in Fields(klass))
        {
            if (candidate.IsStatic != isStatic || candidate.Name != name) continue;
            field = candidate;
            return true;
        }
        field = default;
        return false;
    }

    private long StaticData(long klass)
    {
        var runtimeInfo = _memory.Pointer(klass + ClassRuntimeInfo);
        if (runtimeInfo == 0) return 0;
        // A player build runs everything in the root domain, whose id is 0.
        var vtable = _memory.Pointer(runtimeInfo + RuntimeInfoVTables);
        if (vtable == 0) return 0;
        if (_memory.Pointer(vtable + VTableClass) != klass) throw new MonoReadException($"The vtable of {NameOfClass(klass)} belongs to another class.");
        return _memory.Pointer(vtable + VTableSlots + 8L * _memory.Int32(klass + ClassVTableSize));
    }

    /// <summary>
    /// The entries of a System.Collections.Generic.Dictionary in the layout of Unity's class library: _entries holds
    /// { hashCode, next, key, value } structs, _count how many are in use. The array is read in one piece, and again
    /// when _version shows that the dictionary changed meanwhile.
    /// </summary>
    private DictionaryEntries Entries(long dictionary, int keySize, int valueSize)
    {
        for (var attempt = 1; ; attempt++)
        {
            var version = Int32(dictionary, "_version");
            var array = Reference(dictionary, "_entries");
            var count = Int32(dictionary, "_count");
            if (array == 0 || count == 0) return new DictionaryEntries([], 0, 0, 0, 0, 0);

            var arrayClass = ClassOf(array);
            var entryClass = _memory.Pointer(arrayClass); // element_class
            var size = _memory.Int32(arrayClass + ClassElementSize);
            var length = _memory.Pointer(array + ArrayLength);
            if (count < 0 || count > length || size is <= 0 or > 1024 || (long)count * size > MaxDictionaryBytes)
                throw new MonoReadException("Unexpected dictionary layout.");
            // A value type's field offsets count the object header it has when boxed.
            var hash = Field(entryClass, "hashCode", isStatic: false).Offset - ObjectHeader;
            var key = Field(entryClass, "key", isStatic: false).Offset - ObjectHeader;
            var value = Field(entryClass, "value", isStatic: false).Offset - ObjectHeader;
            if (hash < 0 || hash + 4 > size || key < 0 || key + keySize > size || value < 0 || value + valueSize > size)
                throw new MonoReadException("Unexpected dictionary entry layout.");

            var data = _memory.Read(array + ArrayData, count * size);
            if (Int32(dictionary, "_version") == version) return new DictionaryEntries(data, count, size, hash, key, value);
            if (attempt == 3) throw new MonoReadException("The dictionary kept changing while it was read.");
        }
    }

    private readonly record struct DictionaryEntries(byte[] Data, int Count, int Size, int Hash, int Key, int Value)
    {
        /// <summary>Entry <paramref name="index"/>; empty when it was removed, which a negative hash code marks.</summary>
        public ReadOnlySpan<byte> Live(int index)
        {
            var entry = Data.AsSpan(index * Size, Size);
            return BinaryPrimitives.ReadInt32LittleEndian(entry[Hash..]) < 0 ? default : entry;
        }
    }
}
