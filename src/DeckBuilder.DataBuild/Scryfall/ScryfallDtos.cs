using System.Text.Json.Serialization;

namespace DeckBuilder.DataBuild.Scryfall;

public sealed class BulkDataList
{
    public BulkDataItem[] Data { get; set; } = [];
}

public sealed class BulkDataItem
{
    public string Type { get; set; } = "";
    public string Name { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
    public string? JsonlDownloadUri { get; set; }
    public string? DownloadUri { get; set; }
    public long CompressedSize { get; set; }
    public long Size { get; set; }
}

public sealed class ImageUris
{
    public string? Small { get; set; }
    public string? Normal { get; set; }
    public string? Large { get; set; }
}

public sealed class ScryfallFace
{
    public string Name { get; set; } = "";
    public string? ManaCost { get; set; }
    public string? TypeLine { get; set; }
    public string? OracleText { get; set; }
    public string[]? Colors { get; set; }
    public string? Power { get; set; }
    public string? Toughness { get; set; }
    public double? Cmc { get; set; }
    public string? OracleId { get; set; }
    public ImageUris? ImageUris { get; set; }
}

public sealed class ScryfallCard
{
    public string Id { get; set; } = "";
    public string? OracleId { get; set; }
    public string Name { get; set; } = "";
    public string Lang { get; set; } = "";
    public string Set { get; set; } = "";
    public string SetName { get; set; } = "";
    public string SetType { get; set; } = "";
    public string CollectorNumber { get; set; } = "";
    public string Layout { get; set; } = "";
    public ScryfallFace[]? CardFaces { get; set; }
    public string? ManaCost { get; set; }
    public double Cmc { get; set; }
    public string? TypeLine { get; set; }
    public string? OracleText { get; set; }
    public string[]? Colors { get; set; }
    public string[]? ColorIdentity { get; set; }
    public string[]? ProducedMana { get; set; }
    public string[]? Keywords { get; set; }
    public Dictionary<string, string>? Legalities { get; set; }
    public string Rarity { get; set; } = "";
    public int? EdhrecRank { get; set; }
    public bool Promo { get; set; }
    public bool Digital { get; set; }
    public string ReleasedAt { get; set; } = "";
    public string? Power { get; set; }
    public string? Toughness { get; set; }
    public ImageUris? ImageUris { get; set; }
    public string[]? Games { get; set; }
    public bool? HighresImage { get; set; }
    public string? BorderColor { get; set; }
    /// <summary>MTG Arena card id (grpId) of this printing, when it exists on Arena.</summary>
    public int? ArenaId { get; set; }
}

public sealed class ScryfallTagHeader
{
    public string Id { get; set; } = "";
    public string Slug { get; set; } = "";
    public string? Label { get; set; }
    public string? Type { get; set; }
    public string[]? ParentIds { get; set; }
    public string[]? ChildIds { get; set; }
}

public sealed class ScryfallTagging
{
    public string? OracleId { get; set; }
    public string? IllustrationId { get; set; }
    public string? Weight { get; set; }
}

public sealed class ScryfallTag
{
    public string Id { get; set; } = "";
    public string Slug { get; set; } = "";
    public string? Label { get; set; }
    public string? Type { get; set; }
    public string[]? ParentIds { get; set; }
    public string[]? ChildIds { get; set; }
    public ScryfallTagging[]? Taggings { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(BulkDataList))]
[JsonSerializable(typeof(ScryfallCard))]
[JsonSerializable(typeof(ScryfallTag))]
[JsonSerializable(typeof(ScryfallTagHeader))]
public partial class ScryfallJsonContext : JsonSerializerContext
{
}
