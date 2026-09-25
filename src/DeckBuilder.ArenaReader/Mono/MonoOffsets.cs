namespace DeckBuilder.ArenaReader.Mono;

/// <summary>
/// Offsets into the structures of the Mono runtime in MTG Arena's 64-bit Unity 6 player (MonoBleedingEdge,
/// mono-2.0-bdwgc.dll), as declared in Mono's domain-internals.h, class-private-definition.h and object-internals.h
/// and checked against the running client. Another Unity version may move them; the reader validates what it
/// follows and reports the collection as unreadable rather than guessing.
/// </summary>
internal static class MonoOffsets
{
    // MonoDomain
    public const int DomainAssemblies = 0xA0;   // GSList *domain_assemblies; a GSList node is { data, next }

    // MonoAssembly
    public const int AssemblyName = 0x10;       // aname.name
    public const int AssemblyImage = 0x60;      // MonoImage *image

    // MonoImage and its MonoInternalHashTable class_cache
    public const int ImageClassCache = 0x4D0;
    public const int HashTableSize = 0x18;
    public const int HashTableTable = 0x20;

    // MonoClass (MonoClassDef for the last two)
    public const int ClassKind = 0x1B;          // MonoTypeKind class_kind
    public const int ClassParent = 0x30;
    public const int ClassName = 0x48;
    public const int ClassNamespace = 0x50;
    public const int ClassVTableSize = 0x5C;
    public const int ClassElementSize = 0x90;   // sizes.element_size, for array classes
    public const int ClassFields = 0x98;        // MonoClassField *fields
    public const int ClassRuntimeInfo = 0xD0;   // MonoClassRuntimeInfo *runtime_info
    public const int ClassFieldCount = 0x100;
    public const int ClassNextInCache = 0x108;  // next_class_cache

    // MonoClassField: { MonoType *type; const char *name; MonoClass *parent; int offset; }
    public const int FieldSize = 0x20;
    public const int FieldType = 0x00;
    public const int FieldName = 0x08;
    public const int FieldParent = 0x10;
    public const int FieldOffset = 0x18;

    // MonoType
    public const int TypeAttributes = 0x08;     // FIELD_ATTRIBUTE_* for a field's type

    // MonoClassRuntimeInfo: { guint16 max_domain; MonoVTable *domain_vtables[]; }
    public const int RuntimeInfoVTables = 0x08;

    // MonoVTable
    public const int VTableClass = 0x00;
    public const int VTableSlots = 0x48;        // gpointer vtable[]: the method slots, then the static data pointer

    // MonoObject and MonoArray
    public const int ObjectHeader = 0x10;       // vtable, synchronisation; also counted in value type field offsets
    public const int ArrayLength = 0x18;
    public const int ArrayData = 0x20;

    // MonoTypeKind
    public const byte KindDefinition = 1;
    public const byte KindGenericDefinition = 2;

    // Field attributes
    public const ushort FieldStatic = 0x10;
    public const ushort FieldLiteral = 0x40;
}
