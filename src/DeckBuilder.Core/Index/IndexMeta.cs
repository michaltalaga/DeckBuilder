using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Index;

public sealed class TagInfo
{
    public int Id { get; set; }
    public string Key { get; set; } = "";
    public LocalizedText Name { get; set; } = new();
    public string Category { get; set; } = "";
}

public sealed class RuleInfo
{
    public int Id { get; set; }
    public int TagId { get; set; }
    public string Key { get; set; } = "";
    public string Summary { get; set; } = "";
}

/// <summary>Everything the engine needs besides the card columns: tag catalog, rules, archetypes and settings.</summary>
public sealed class IndexMeta
{
    public int Schema { get; set; } = IndexDocument.CurrentSchema;
    public string Version { get; set; } = "";
    public string ScryfallUpdatedAt { get; set; } = "";
    public string BuiltAt { get; set; } = "";
    public int CardCount { get; set; }
    public int PrintingCount { get; set; }
    public TagInfo[] Tags { get; set; } = [];
    public RuleInfo[] Rules { get; set; } = [];
    public string[] Formats { get; set; } = [];
    public ArchetypeDefinition[] Archetypes { get; set; } = [];
    public EngineSettings Settings { get; set; } = new();
}

public sealed class IndexFileInfo
{
    public string Path { get; set; } = "";
    public long Bytes { get; set; }
    public string Sha256 { get; set; } = "";
}

/// <summary>The only mutable file of the data folder; points at the current versioned index.</summary>
public sealed class IndexManifest
{
    public int Schema { get; set; } = IndexDocument.CurrentSchema;
    public string Version { get; set; } = "";
    public string ScryfallUpdatedAt { get; set; } = "";
    public string BuiltAt { get; set; } = "";
    public int CardCount { get; set; }
    public IndexFileInfo Cards { get; set; } = new();
    public IndexFileInfo Meta { get; set; } = new();
    public IndexFileInfo PrintingIds { get; set; } = new();
    /// <summary>MTG Arena card ids → card index (arena-ids.bin); an empty path in indexes built before it existed.</summary>
    public IndexFileInfo ArenaIds { get; set; } = new();
    /// <summary>Rules text by card index (texts.json.gz); an empty path in indexes built before it existed.</summary>
    public IndexFileInfo Texts { get; set; } = new();
    /// <summary>Set codes that have a printing shard under &lt;version&gt;/printings/.</summary>
    public string[] Sets { get; set; } = [];
}
