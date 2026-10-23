using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Index;

/// <summary>The runtime card database: cards and name lookups.</summary>
public sealed class CardIndex
{
    private readonly Dictionary<string, int[]> _byName;
    private readonly Dictionary<string, int[]> _byFaceName;
    private readonly Dictionary<Color, Card> _basics;

    private CardIndex(IndexMeta meta, Card[] cards, Dictionary<string, int[]> byName, Dictionary<string, int[]> byFaceName)
    {
        Meta = meta;
        Cards = cards;
        _byName = byName;
        _byFaceName = byFaceName;
        _basics = new Dictionary<Color, Card>();
        foreach (var card in cards)
        {
            if (!card.IsBasicLand || (card.Types & CardType.Snow) != 0) continue;
            if (Colors.TryBasicLandColor(card.Name, out var color) || card.Name == "Wastes") _basics.TryAdd(color, card);
        }
    }

    public IndexMeta Meta { get; }

    public Card[] Cards { get; }

    public string Version => Meta.Version;

    /// <summary>Whether the index knows which cards are on MTG Arena (<see cref="Card.ArenaRarity"/>).</summary>
    public bool HasArena { get; private init; }

    /// <summary>The basic land of each color, and Wastes under <see cref="Color.None"/> (the basic of a colorless deck).</summary>
    public IReadOnlyDictionary<Color, Card> Basics => _basics;

    public IEnumerable<KeyValuePair<string, int[]>> NameEntries => _byName;

    public IReadOnlyList<Card> FindByName(string normalizedName)
        => _byName.TryGetValue(normalizedName, out var ids) ? ids.Select(i => Cards[i]).ToArray() : [];

    public IReadOnlyList<Card> FindByFaceName(string normalizedName)
        => _byFaceName.TryGetValue(normalizedName, out var ids) ? ids.Select(i => Cards[i]).ToArray() : [];

    /// <summary>Attaches canonical printing ids given as GUID strings, in card order.</summary>
    public void SetPrintingIds(IReadOnlyList<string> ids)
    {
        for (var i = 0; i < Cards.Length && i < ids.Count; i++) Cards[i].CanonicalPrintingId = ids[i] ?? "";
    }

    /// <summary>Attaches canonical printing ids (16 bytes per card, in card order).</summary>
    public void SetPrintingIds(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < Cards.Length * 16) throw new ArgumentException("Printing id blob is too short.", nameof(bytes));
        for (var i = 0; i < Cards.Length; i++)
            Cards[i].CanonicalPrintingId = new Guid(bytes.Slice(i * 16, 16)).ToString();
    }

    public static CardIndex Build(IndexDocument doc, IndexMeta meta)
    {
        if (doc.Schema != IndexDocument.CurrentSchema) throw new InvalidDataException($"Unsupported index schema {doc.Schema}.");
        var n = doc.Count;
        var arena = doc.ArenaRarity.Length == n;
        var cards = new Card[n];
        var byName = new Dictionary<string, List<int>>(n, StringComparer.Ordinal);
        var byFace = new Dictionary<string, List<int>>(n / 8, StringComparer.Ordinal);

        for (var i = 0; i < n; i++)
        {
            var faces = Array.Empty<CardFace>();
            var faceStart = doc.FaceOff[i];
            var faceEnd = doc.FaceOff[i + 1];
            if (faceEnd > faceStart)
            {
                faces = new CardFace[faceEnd - faceStart];
                for (var f = faceStart; f < faceEnd; f++)
                    faces[f - faceStart] = new CardFace(doc.FaceName[f], doc.FaceCost[f], doc.FaceType[f]);
            }

            var card = new Card
            {
                Id = i,
                Name = doc.Name[i],
                ManaCostText = doc.ManaCost[i],
                Cmc = doc.Cmc[i],
                EffectiveMv = doc.Mv[i],
                Types = (CardType)doc.Types[i],
                TypeLine = doc.TypeLine[i],
                Colors = (Color)doc.Colors[i],
                Identity = (Color)doc.Identity[i],
                Produced = (Color)doc.Produced[i],
                LegalityMask = doc.Legal[i],
                Rarity = (Rarity)doc.Rarity[i],
                ArenaRarity = arena && doc.ArenaRarity[i] >= 0 ? (Rarity)doc.ArenaRarity[i] : null,
                Power = doc.Power[i],
                Toughness = doc.Toughness[i],
                EdhrecRank = doc.Rank[i],
                Set = doc.Set[i],
                CollectorNumber = doc.Number[i],
                Layout = (Layout)doc.Layout[i],
                Faces = faces,
            };
            cards[i] = card;

            Add(byName, NameKey.Normalize(card.Name), i);
            if (faces.Length > 0)
            {
                foreach (var face in faces) Add(byFace, NameKey.Normalize(face.Name), i);
            }
        }

        return new CardIndex(meta, cards, Freeze(byName), Freeze(byFace)) { HasArena = arena };
    }

    private static void Add(Dictionary<string, List<int>> map, string key, int id)
    {
        if (key.Length == 0) return;
        if (!map.TryGetValue(key, out var list)) map[key] = list = new List<int>(1);
        if (!list.Contains(id)) list.Add(id);
    }

    private static Dictionary<string, int[]> Freeze(Dictionary<string, List<int>> map)
    {
        var result = new Dictionary<string, int[]>(map.Count, StringComparer.Ordinal);
        foreach (var (key, list) in map) result[key] = list.ToArray();
        return result;
    }
}
