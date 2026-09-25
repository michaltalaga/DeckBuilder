using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Index;

/// <summary>The runtime card database: cards, name lookups, tag catalog and archetypes.</summary>
public sealed class CardIndex
{
    private readonly Dictionary<string, int[]> _byName;
    private readonly Dictionary<string, int[]> _byFaceName;
    private readonly Dictionary<string, int> _tagIds;
    private readonly Dictionary<int, TagInfo> _tags;
    private readonly Dictionary<int, RuleInfo> _rules;
    private readonly Dictionary<Color, Card> _basics;

    private CardIndex(IndexMeta meta, Card[] cards, Dictionary<string, int[]> byName, Dictionary<string, int[]> byFaceName)
    {
        Meta = meta;
        Cards = cards;
        _byName = byName;
        _byFaceName = byFaceName;
        _tagIds = meta.Tags.ToDictionary(t => t.Key, t => t.Id, StringComparer.Ordinal);
        _tags = meta.Tags.ToDictionary(t => t.Id);
        _rules = meta.Rules.ToDictionary(r => r.Id);
        _basics = new Dictionary<Color, Card>();
        foreach (var card in cards)
        {
            if (card.IsBasicLand && (card.Types & CardType.Snow) == 0 && Colors.TryBasicLandColor(card.Name, out var color) && !_basics.ContainsKey(color))
                _basics[color] = card;
        }
    }

    public IndexMeta Meta { get; }

    public Card[] Cards { get; }

    public string Version => Meta.Version;

    /// <summary>True when at least one card carries a rating from config/card-ratings.jsonl.</summary>
    public bool HasRatings { get; private init; }

    public IReadOnlyDictionary<Color, Card> Basics => _basics;

    public IEnumerable<KeyValuePair<string, int[]>> NameEntries => _byName;

    public bool TryGetTagId(string key, out int id)
    {
        if (_tagIds.TryGetValue(key, out id)) return true;
        id = -1;
        return false;
    }

    public TagInfo? GetTag(int id) => _tags.GetValueOrDefault(id);

    public RuleInfo? GetRule(int id) => _rules.GetValueOrDefault(id);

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
        for (var a = 0; a < meta.Archetypes.Length; a++) meta.Archetypes[a].Ordinal = a;
        var rated = doc.Rating.Length == n;
        var stride = doc.FitKeys.Length;
        // Fit columns follow the rating file's archetypes; map them onto the meta order (a new archetype stays unrated).
        var fitColumn = meta.Archetypes.Select(a => Array.IndexOf(doc.FitKeys, a.Id)).ToArray();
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

            var tagStart = doc.TagOff[i];
            var tagEnd = doc.TagOff[i + 1];
            var tags = new TagHit[tagEnd - tagStart];
            for (var t = tagStart; t < tagEnd; t++)
            {
                var v = doc.TagVal[t];
                tags[t - tagStart] = new TagHit(v >> IndexDocument.TagIdShift, (v >> IndexDocument.RuleIdShift) & IndexDocument.RuleIdMask, (TagSource)(v & IndexDocument.SourceMask));
            }

            var rating = rated ? doc.Rating[i] : -1;
            var fit = Array.Empty<int>();
            if (rating >= 0)
            {
                fit = new int[fitColumn.Length];
                for (var a = 0; a < fit.Length; a++) fit[a] = fitColumn[a] < 0 ? -1 : doc.Fit[i * stride + fitColumn[a]];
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
                Power = doc.Power[i],
                Toughness = doc.Toughness[i],
                EdhrecRank = doc.Rank[i],
                Set = doc.Set[i],
                CollectorNumber = doc.Number[i],
                Layout = (Layout)doc.Layout[i],
                Faces = faces,
                Tags = tags,
                Rating = rating,
                Fit = fit,
            };
            cards[i] = card;

            Add(byName, NameKey.Normalize(card.Name), i);
            if (faces.Length > 0)
            {
                foreach (var face in faces) Add(byFace, NameKey.Normalize(face.Name), i);
            }
        }

        var index = new CardIndex(meta, cards, Freeze(byName), Freeze(byFace)) { HasRatings = cards.Any(c => c.IsRated) };
        RoleDeriver.Apply(index);
        return index;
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
