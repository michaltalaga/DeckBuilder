using System.Security.Cryptography;
using System.Text;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.DataBuild.Build;
using DeckBuilder.DataBuild.Config;
using DeckBuilder.DataBuild.Tagging;
using DeckBuilder.DataBuild.Themes;

namespace DeckBuilder.Core.Tests;

public static class TestPaths
{
    public static string ConfigDir { get; } = Find();

    private static string Find()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "config");
            if (File.Exists(Path.Combine(candidate, "tags.yaml"))) return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("config folder not found above " + AppContext.BaseDirectory);
    }
}

/// <summary>Builds small indexes from hand-written cards, tagged with the real rules from config/tags.yaml.</summary>
public static class Synthetic
{
    private static readonly Lazy<CompiledConfig> ConfigLazy = new(() => ConfigLoader.Load(TestPaths.ConfigDir));

    public static CompiledConfig Config => ConfigLazy.Value;

    public static ProcessedCard Card(
        string name,
        string cost,
        string typeLine,
        string oracle = "",
        string? identity = null,
        string[]? keywords = null,
        int power = -1,
        int toughness = -1,
        int rank = 0,
        string? produced = null,
        string set = "tst",
        string number = "1",
        FaceData[]? faces = null,
        Layout layout = Layout.Normal,
        int? effectiveMv = null)
    {
        var mc = ManaCost.Parse(cost);
        var colors = mc.Colors;
        var types = TypeLineParser.ParseTypes(typeLine);
        keywords ??= [];
        if (keywords.Contains("Changeling")) types |= CardType.Changeling;
        if (layout is Layout.Transform or Layout.ModalDfc) types |= CardType.HasBackFace;
        var faceList = faces ?? [new FaceData { Name = name, ManaCost = cost, TypeLine = typeLine, OracleText = oracle, Power = power, Toughness = toughness, Colors = colors }];
        var legal = 0;
        foreach (var f in Formats.All) legal |= Formats.LegalBit(f);
        return new ProcessedCard
        {
            OracleId = StableGuid("oracle:" + name),
            Name = name,
            PrimaryManaCost = cost,
            Cmc = mc.ManaValue,
            EffectiveMv = effectiveMv ?? mc.ManaValue,
            Types = types,
            TypeLine = typeLine,
            Colors = colors,
            Identity = identity is null ? colors : Colors.Parse(identity == "C" ? "" : identity),
            Produced = Colors.Parse(produced),
            LegalityMask = legal,
            Rarity = Rarity.Common,
            Power = power,
            Toughness = toughness,
            EdhrecRank = rank,
            Layout = layout,
            Faces = faceList,
            Keywords = keywords,
            CanonicalPrintingId = StableGuid("printing:" + name),
            Set = set,
            CollectorNumber = number,
            ImageSmall = null,
        };
    }

    public static ProcessedCard[] Basics() =>
    [
        Card("Plains", "", "Basic Land — Plains", "({T}: Add {W}.)", identity: "C", produced: "W"),
        Card("Island", "", "Basic Land — Island", "({T}: Add {U}.)", identity: "C", produced: "U"),
        Card("Swamp", "", "Basic Land — Swamp", "({T}: Add {B}.)", identity: "C", produced: "B"),
        Card("Mountain", "", "Basic Land — Mountain", "({T}: Add {R}.)", identity: "C", produced: "R"),
        Card("Forest", "", "Basic Land — Forest", "({T}: Add {G}.)", identity: "C", produced: "G"),
    ];

    /// <summary>Theme thresholds scaled down to hand-written pools of a dozen cards.</summary>
    public static ThemeSettings SmallPoolThemes { get; } = new()
    {
        MinMembers = 2,
        MinPayoffs = 1,
        DeckMembers = 3,
        DeckPayoffs = 2,
        MemberQuota = 4,
        TribeQuota = 6,
        PayoffQuota = 2,
    };

    /// <summary>Tags the cards with the real rules and themes, writes them into an index document and loads it.</summary>
    public static CardIndex Index(params ProcessedCard[] cards) => Index(SmallPoolThemes, cards);

    public static CardIndex Index(ThemeSettings themeSettings, params ProcessedCard[] cards)
    {
        var all = cards.Concat(Basics()).OrderBy(c => c.Name, StringComparer.Ordinal).ToList();
        var tagger = new RuleTagger(Config.CompiledRules);
        foreach (var card in all)
        {
            card.Tags.Clear();
            var seen = new HashSet<int>();
            foreach (var rule in tagger.Evaluate(card.ToTaggable()))
                if (seen.Add(rule.TagId)) card.Tags.Add(new TagHit(rule.TagId, rule.Id, TagSource.Rule));
        }
        var themes = ThemeBuilder.Build(all, Config, tagger: null, themeSettings);
        var meta = new IndexMeta
        {
            Version = "test",
            Tags = [.. Config.Tags, .. themes.Tags],
            Rules = [.. Config.Rules, .. themes.Rules],
            Formats = Formats.Keys,
            Archetypes = [.. Config.Archetypes, .. themes.Archetypes],
            Settings = Config.Settings,
            CardCount = all.Count,
        };
        // Loading sets per-index state on the archetypes (fit columns): give every index its own copy, as the JSON meta does.
        meta = System.Text.Json.JsonSerializer.Deserialize(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(meta, IndexJsonContext.Default.IndexMeta), IndexJsonContext.Default.IndexMeta)!;
        var doc = IndexWriter.ToDocument(all, Config.Archetypes.Select(a => a.Id).ToArray());
        doc.Version = "test";
        return CardIndex.Build(doc, meta);
    }

    /// <summary>Rates the card: <paramref name="rating"/> overall, the given archetype fits, <paramref name="otherFit"/> for every other archetype.</summary>
    public static ProcessedCard Rated(this ProcessedCard card, int rating, int otherFit, params (string Archetype, int Fit)[] fit)
    {
        var fits = Config.Archetypes.ToDictionary(a => a.Id, _ => otherFit, StringComparer.Ordinal);
        foreach (var (archetype, value) in fit) fits[archetype] = value;
        card.Rating = rating;
        card.Fit = fits;
        return card;
    }

    public static List<CollectionRow> Rows(params (string Name, int Qty)[] cards)
        => cards.Select((c, i) => new CollectionRow(i + 2, c.Name, c.Qty, null, null, null, Finish.Unknown, null)).ToList();

    public static Collection Collection(CardIndex index, params (string Name, int Qty)[] cards)
        => new CollectionMatcher(index).Match(Rows(cards));

    public static string StableGuid(string seed)
    {
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes(seed));
        return new Guid(bytes).ToString();
    }
}
