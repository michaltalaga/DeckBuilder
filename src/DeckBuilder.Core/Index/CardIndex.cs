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

    /// <summary>Whether the index knows which cards are on MTG Arena (<see cref="Card.ArenaRarity"/>).</summary>
    public bool HasArena { get; private init; }

    /// <summary>The theme archetypes, numbered as <see cref="ThemeLink.Theme"/>.</summary>
    public IReadOnlyList<ArchetypeDefinition> Themes { get; private init; } = [];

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
        var rated = doc.Rating.Length == n;
        var arena = doc.ArenaRarity.Length == n;
        var stride = doc.FitKeys.Length;
        // Cards keep the fit columns as stored; each archetype learns its column (a theme, or an archetype added since, has none).
        foreach (var a in meta.Archetypes) a.FitColumn = Array.IndexOf(doc.FitKeys, a.Id);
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
            var fit = rating >= 0 && stride > 0 ? doc.Fit.AsSpan(i * stride, stride).ToArray() : Array.Empty<int>();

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

        var themes = meta.Archetypes.Where(a => a.Theme is not null).ToArray();
        var index = new CardIndex(meta, cards, Freeze(byName), Freeze(byFace)) { HasRatings = cards.Any(c => c.IsRated), HasArena = arena, Themes = themes };
        RoleDeriver.Apply(index);
        LinkThemes(index, themes);
        return index;
    }

    /// <summary>Gives every card its theme links from its theme tags (members and payoffs of each theme).</summary>
    private static void LinkThemes(CardIndex index, ArchetypeDefinition[] themes)
    {
        var byTag = new Dictionary<int, ThemeLink>();
        for (var t = 0; t < themes.Length; t++)
        {
            if (index.TryGetTagId(themes[t].Theme!.MemberTag, out var member)) byTag[member] = new ThemeLink(t, Payoff: false);
            if (index.TryGetTagId(themes[t].Theme!.PayoffTag, out var payoff)) byTag[payoff] = new ThemeLink(t, Payoff: true);
        }
        if (byTag.Count == 0) return;
        var links = new List<ThemeLink>();
        foreach (var card in index.Cards)
        {
            links.Clear();
            foreach (var hit in card.Tags)
                if (byTag.TryGetValue(hit.TagId, out var link)) links.Add(link);
            if (links.Count > 0) card.ThemeLinks = links.ToArray();
        }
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
