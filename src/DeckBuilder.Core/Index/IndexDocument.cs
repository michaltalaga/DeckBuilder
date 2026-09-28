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
    /// <summary>Lowest rarity among the card's MTG Arena printings, -1 when it is not on Arena; empty in indexes built before it existed.</summary>
    public int[] ArenaRarity { get; set; } = [];
    /// <summary>Card rating 0-10, -1 when unrated; empty in an index built without ratings.</summary>
    public int[] Rating { get; set; } = [];
    /// <summary>Archetype ids of the fit columns.</summary>
    public string[] FitKeys { get; set; } = [];
    /// <summary>Fit 0-10 per card and archetype, row-major (Count × FitKeys.Length), -1 when unrated; empty without ratings.</summary>
    public int[] Fit { get; set; } = [];

    public const int TagIdShift = 12;
    public const int RuleIdShift = 2;
    public const int RuleIdMask = 0x3FF;
    public const int SourceMask = 0x3;

    public static int EncodeTag(int tagId, int ruleId, int sources) => (tagId << TagIdShift) | ((ruleId & RuleIdMask) << RuleIdShift) | (sources & SourceMask);

    /// <summary>A self-contained copy holding only the given cards, renumbered 0..n-1 in the given order.</summary>
    public IndexDocument Slice(IReadOnlyList<int> ids)
    {
        var n = ids.Count;
        var doc = new IndexDocument
        {
            Schema = Schema,
            Version = Version,
            Count = n,
            Name = new string[n],
            ManaCost = new string[n],
            Cmc = new int[n],
            Mv = new int[n],
            Types = new int[n],
            TypeLine = new string[n],
            Colors = new int[n],
            Identity = new int[n],
            Produced = new int[n],
            Legal = new int[n],
            Rarity = new int[n],
            Power = new int[n],
            Toughness = new int[n],
            Rank = new int[n],
            Set = new string[n],
            Number = new string[n],
            Layout = new int[n],
            FaceOff = new int[n + 1],
            TagOff = new int[n + 1],
        };
        var faceName = new List<string>();
        var faceCost = new List<string>();
        var faceType = new List<string>();
        var tagVal = new List<int>();
        var stride = FitKeys.Length;
        var rated = Rating.Length == Count;
        var arena = ArenaRarity.Length == Count;
        if (arena) doc.ArenaRarity = new int[n];
        if (rated)
        {
            doc.Rating = new int[n];
            doc.FitKeys = FitKeys;
            doc.Fit = new int[n * stride];
        }
        for (var k = 0; k < n; k++)
        {
            var i = ids[k];
            doc.Name[k] = Name[i];
            doc.ManaCost[k] = ManaCost[i];
            doc.Cmc[k] = Cmc[i];
            doc.Mv[k] = Mv[i];
            doc.Types[k] = Types[i];
            doc.TypeLine[k] = TypeLine[i];
            doc.Colors[k] = Colors[i];
            doc.Identity[k] = Identity[i];
            doc.Produced[k] = Produced[i];
            doc.Legal[k] = Legal[i];
            doc.Rarity[k] = Rarity[i];
            doc.Power[k] = Power[i];
            doc.Toughness[k] = Toughness[i];
            doc.Rank[k] = Rank[i];
            doc.Set[k] = Set[i];
            doc.Number[k] = Number[i];
            doc.Layout[k] = Layout[i];
            doc.FaceOff[k] = faceName.Count;
            for (var f = FaceOff[i]; f < FaceOff[i + 1]; f++)
            {
                faceName.Add(FaceName[f]);
                faceCost.Add(FaceCost[f]);
                faceType.Add(FaceType[f]);
            }
            doc.TagOff[k] = tagVal.Count;
            for (var t = TagOff[i]; t < TagOff[i + 1]; t++) tagVal.Add(TagVal[t]);
            if (arena) doc.ArenaRarity[k] = ArenaRarity[i];
            if (rated)
            {
                doc.Rating[k] = Rating[i];
                Array.Copy(Fit, i * stride, doc.Fit, k * stride, stride);
            }
        }
        doc.FaceOff[n] = faceName.Count;
        doc.TagOff[n] = tagVal.Count;
        doc.FaceName = faceName.ToArray();
        doc.FaceCost = faceCost.ToArray();
        doc.FaceType = faceType.ToArray();
        doc.TagVal = tagVal.ToArray();
        return doc;
    }
}

/// <summary>Value of one entry in a per-set printing shard: card index and Scryfall printing id.</summary>
public sealed class PrintingEntry
{
    public int C { get; set; }
    public string P { get; set; } = "";
}
