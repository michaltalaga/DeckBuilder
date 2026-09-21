using System.Buffers.Binary;
using System.Text;
using DeckBuilder.ArenaReader.Mono;
using static DeckBuilder.ArenaReader.Mono.MonoOffsets;

namespace DeckBuilder.ArenaReader.Tests;

/// <summary>An address space of page-sized blocks with unmapped gaps between them.</summary>
internal sealed class FakeProcessMemory : IProcessMemory
{
    private const int Page = 0x1000;
    private readonly List<(long Start, byte[] Bytes)> _blocks = [];
    private long _next = 0x1000_0000;

    public long Allocate(int size)
    {
        var start = _next;
        var length = (size + Page - 1) / Page * Page;
        _blocks.Add((start, new byte[length]));
        _next += length + Page; // an unmapped page after every block
        return start;
    }

    public long String(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value + "\0");
        var at = Allocate(bytes.Length);
        Write(at, bytes);
        return at;
    }

    public void Write(long address, ReadOnlySpan<byte> bytes) => bytes.CopyTo(Block(address, bytes.Length));

    public void Int64(long address, long value) => BinaryPrimitives.WriteInt64LittleEndian(Block(address, 8), value);

    public void Int32(long address, int value) => BinaryPrimitives.WriteInt32LittleEndian(Block(address, 4), value);

    public long ReadInt64(long address) => BinaryPrimitives.ReadInt64LittleEndian(Block(address, 8));

    public int ReadInt32(long address) => BinaryPrimitives.ReadInt32LittleEndian(Block(address, 4));

    public bool TryRead(long address, Span<byte> buffer)
    {
        foreach (var (start, bytes) in _blocks)
        {
            if (address < start || address + buffer.Length > start + bytes.Length) continue;
            bytes.AsSpan((int)(address - start), buffer.Length).CopyTo(buffer);
            return true;
        }
        return false;
    }

    private Span<byte> Block(long address, int length)
    {
        foreach (var (start, bytes) in _blocks)
            if (address >= start && address + length <= start + bytes.Length) return bytes.AsSpan((int)(address - start), length);
        throw new ArgumentOutOfRangeException(nameof(address), $"0x{address:X} is not allocated.");
    }
}

internal sealed record FakeField(string Name, int Offset, bool Static = false, bool Literal = false);

/// <summary>
/// Lays out the Mono structures the reader follows, at the offsets of <see cref="MonoOffsets"/>: a runtime module
/// exporting mono_get_root_domain, the root domain and its assemblies, class caches, classes with fields and static
/// data, objects, arrays and dictionaries in the layout of Unity's class library.
/// </summary>
internal sealed class FakeMono
{
    private const int GlobalOffset = 0x800;
    private readonly long _domain;
    private int _classes;

    public FakeMono()
    {
        _domain = Memory.Allocate(0x200);
        Module = BuildModule();
    }

    public FakeProcessMemory Memory { get; } = new();

    public long Module { get; }

    /// <summary>The global mono_get_root_domain returns; 0 before Mono has created the domain.</summary>
    public void SetRootDomain(long domain) => Memory.Int64(Module + GlobalOffset, domain);

    /// <summary>A loaded assembly; returns its image, whose class cache has <paramref name="buckets"/> buckets.</summary>
    public long AddAssembly(string name, int buckets = 5)
    {
        var image = Memory.Allocate(ImageClassCache + 0x40);
        Memory.Int32(image + ImageClassCache + HashTableSize, buckets);
        Memory.Int64(image + ImageClassCache + HashTableTable, Memory.Allocate(buckets * 8));
        var assembly = Memory.Allocate(0x80);
        Memory.Int64(assembly + AssemblyName, Memory.String(name));
        Memory.Int64(assembly + AssemblyImage, image);
        // Prepend a GSList node { data, next }.
        var node = Memory.Allocate(16);
        Memory.Int64(node, assembly);
        Memory.Int64(node + 8, Memory.ReadInt64(_domain + DomainAssemblies));
        Memory.Int64(_domain + DomainAssemblies, node);
        return image;
    }

    /// <summary>
    /// A class with its fields and a root-domain vtable (static data after the method slots). Pass image 0 for a class
    /// outside any class cache, such as an instantiated generic (<paramref name="kind"/> 3).
    /// </summary>
    public long AddClass(long image, string ns, string name, FakeField[] fields, long parent = 0, byte kind = KindDefinition, int vtableSize = 4)
    {
        var klass = Memory.Allocate(0x120);
        Memory.Write(klass + ClassKind, [kind]);
        Memory.Int64(klass + ClassParent, parent);
        Memory.Int64(klass + ClassName, Memory.String(name));
        Memory.Int64(klass + ClassNamespace, Memory.String(ns));
        Memory.Int32(klass + ClassVTableSize, vtableSize);
        Memory.Int32(klass + ClassFieldCount, fields.Length);
        if (fields.Length > 0)
        {
            var array = Memory.Allocate(fields.Length * FieldSize);
            for (var i = 0; i < fields.Length; i++)
            {
                var field = fields[i];
                var type = Memory.Allocate(0x10);
                var attributes = (field.Static || field.Literal ? FieldStatic : 0) | (field.Literal ? FieldLiteral : 0);
                Memory.Write(type + TypeAttributes, BitConverter.GetBytes((ushort)attributes));
                var entry = array + (long)i * FieldSize;
                Memory.Int64(entry + FieldType, type);
                Memory.Int64(entry + FieldName, Memory.String(field.Name));
                Memory.Int64(entry + FieldParent, klass);
                Memory.Int32(entry + FieldOffset, field.Offset);
            }
            Memory.Int64(klass + ClassFields, array);
        }

        var vtable = Memory.Allocate(VTableSlots + 8 * (vtableSize + 1));
        Memory.Int64(vtable + VTableClass, klass);
        var runtimeInfo = Memory.Allocate(0x10);
        Memory.Int64(runtimeInfo + RuntimeInfoVTables, vtable);
        Memory.Int64(klass + ClassRuntimeInfo, runtimeInfo);
        if (fields.Any(f => f.Static && !f.Literal)) Memory.Int64(vtable + VTableSlots + 8L * vtableSize, Memory.Allocate(0x100));

        if (image != 0)
        {
            var bucket = Memory.ReadInt64(image + ImageClassCache + HashTableTable) + 8L * (_classes++ % Memory.ReadInt32(image + ImageClassCache + HashTableSize));
            Memory.Int64(klass + ClassNextInCache, Memory.ReadInt64(bucket));
            Memory.Int64(bucket, klass);
        }
        return klass;
    }

    /// <summary>A zeroed object of the class.</summary>
    public long New(long klass, int size = 0x80)
    {
        var obj = Memory.Allocate(size);
        Memory.Int64(obj, VTable(klass));
        return obj;
    }

    public void SetStatic(long klass, int offset, long value)
        => Memory.Int64(Memory.ReadInt64(VTable(klass) + VTableSlots + 8L * Memory.ReadInt32(klass + ClassVTableSize)) + offset, value);

    /// <summary>
    /// A Dictionary&lt;TKey, TValue&gt; with keys and values of the given sizes (4 or 8 bytes); an entry with a negative
    /// hash code is a removed one.
    /// </summary>
    public long NewDictionary(int keySize, int valueSize, params (int Hash, long Key, long Value)[] entries)
    {
        const int key = 8;
        var value = Align(key + keySize, valueSize);
        var entrySize = Align(value + valueSize, Math.Max(keySize, valueSize));
        var entryClass = AddClass(0, "", "Entry",
            [new("hashCode", ObjectHeader), new("next", ObjectHeader + 4), new("key", ObjectHeader + key), new("value", ObjectHeader + value)],
            kind: 3);
        var arrayClass = AddClass(0, "System.Collections.Generic", "Entry[]", [], kind: 5);
        Memory.Int64(arrayClass, entryClass); // element_class
        Memory.Int32(arrayClass + ClassElementSize, entrySize);
        var dictionaryClass = AddClass(0, "System.Collections.Generic", "Dictionary`2",
            [new("_buckets", 0x10), new("_entries", 0x18), new("_count", 0x20), new("_freeList", 0x24), new("_freeCount", 0x28), new("_version", 0x2C), new("_comparer", 0x30)],
            kind: 3);

        // Room for one more entry than used, like a dictionary that has grown.
        var array = New(arrayClass, ArrayData + entrySize * (entries.Length + 1));
        Memory.Int64(array + ArrayLength, entries.Length + 1);
        for (var i = 0; i < entries.Length; i++)
        {
            var at = array + ArrayData + (long)i * entrySize;
            Memory.Int32(at, entries[i].Hash);
            Memory.Int32(at + 4, -1);
            Write(at + key, keySize, entries[i].Key);
            Write(at + value, valueSize, entries[i].Value);
        }
        var dictionary = New(dictionaryClass);
        Memory.Int64(dictionary + 0x18, array);
        Memory.Int32(dictionary + 0x20, entries.Length);
        Memory.Int32(dictionary + 0x2C, 7);
        return dictionary;
    }

    private long VTable(long klass) => Memory.ReadInt64(Memory.ReadInt64(klass + ClassRuntimeInfo) + RuntimeInfoVTables);

    private void Write(long address, int size, long value)
    {
        if (size == 8) Memory.Int64(address, value);
        else Memory.Int32(address, (int)value);
    }

    private static int Align(int value, int alignment) => (value + alignment - 1) / alignment * alignment;

    /// <summary>A PE image exporting mono_get_root_domain as "mov rax, [rip + disp32]; ret" over a global holding the domain.</summary>
    private long BuildModule()
    {
        var module = Memory.Allocate(0x1000);
        Memory.Int32(module + 0x3C, 0x80);                  // e_lfanew
        Memory.Int32(module + 0x80, 0x4550);                // "PE\0\0"
        Memory.Int32(module + 0x80 + 0x18 + 0x70, 0x200);   // export directory
        Memory.Int32(module + 0x200 + 0x18, 2);             // number of names
        Memory.Int32(module + 0x200 + 0x1C, 0x300);         // functions
        Memory.Int32(module + 0x200 + 0x20, 0x340);         // names, sorted
        Memory.Int32(module + 0x200 + 0x24, 0x380);         // name ordinals
        Memory.Write(module + 0x400, "mono_domain_get\0"u8);
        Memory.Write(module + 0x420, "mono_get_root_domain\0"u8);
        Memory.Int32(module + 0x340, 0x400);
        Memory.Int32(module + 0x344, 0x420);
        Memory.Write(module + 0x380, [0, 0, 1, 0]);
        Memory.Int32(module + 0x300, 0x500);
        Memory.Int32(module + 0x304, 0x600);
        Memory.Write(module + 0x600, [0x48, 0x8B, 0x05]);
        Memory.Int32(module + 0x603, GlobalOffset - (0x600 + 7));
        Memory.Write(module + 0x607, [0xC3]);
        Memory.Int64(module + GlobalOffset, _domain);
        return module;
    }
}
