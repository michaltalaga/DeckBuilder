namespace DeckBuilder.Core.Index;

/// <summary>What the card columns were built from and when, and the formats of the legality mask.</summary>
public sealed class IndexMeta
{
    public int Schema { get; set; } = IndexDocument.CurrentSchema;
    public string Version { get; set; } = "";
    public string ScryfallUpdatedAt { get; set; } = "";
    public string BuiltAt { get; set; } = "";
    public int CardCount { get; set; }
    public string[] Formats { get; set; } = [];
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
    /// <summary>Set codes of the indexed printings; a "t" + set code set that is not among them holds tokens.</summary>
    public string[] Sets { get; set; } = [];
}
