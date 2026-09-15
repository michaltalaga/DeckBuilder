namespace DeckBuilder.Core.Index;

/// <summary>
/// Columnar card index (struct of arrays). Every array has one entry per card unless noted;
/// faces and tags use CSR offsets (N+1 entries) into flat value arrays.
/// </summary>
public sealed class IndexDocument
{
    public const int CurrentSchema = 1;

    public int Schema { get; set; } = CurrentSchema;
    public string Version { get; set; } = "";
    public int Count { get; set; }
    public string[] Name { get; set; } = [];
    public string[] ManaCost { get; set; } = [];
    public int[] Cmc { get; set; } = [];
    public int[] Mv { get; set; } = [];
    public int[] Types { get; set; } = [];
    public string[] TypeLine { get; set; } = [];
    public int[] Colors { get; set; } = [];
    public int[] Identity { get; set; } = [];
    public int[] Produced { get; set; } = [];
    public int[] Legal { get; set; } = [];
    public int[] Rarity { get; set; } = [];
    public int[] Power { get; set; } = [];
    public int[] Toughness { get; set; } = [];
    public int[] Rank { get; set; } = [];
    public string[] Set { get; set; } = [];
    public string[] Number { get; set; } = [];
    public int[] Layout { get; set; } = [];
    public int[] FaceOff { get; set; } = [];
    public string[] FaceName { get; set; } = [];
    public string[] FaceCost { get; set; } = [];
    public string[] FaceType { get; set; } = [];
    public int[] TagOff { get; set; } = [];
    public int[] TagVal { get; set; } = [];

    public const int TagIdShift = 12;
    public const int RuleIdShift = 2;
    public const int RuleIdMask = 0x3FF;
    public const int SourceMask = 0x3;

    public static int EncodeTag(int tagId, int ruleId, int sources) => (tagId << TagIdShift) | ((ruleId & RuleIdMask) << RuleIdShift) | (sources & SourceMask);
}

/// <summary>Value of one entry in a per-set printing shard: card index and Scryfall printing id.</summary>
public sealed class PrintingEntry
{
    public int C { get; set; }
    public string P { get; set; } = "";
}
