using System.Security.Cryptography;
using System.Text;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.DataBuild.Build;

namespace DeckBuilder.Core.Tests;

/// <summary>A small index of hand-written cards, with their rules text as the API and the CLI load it.</summary>
public sealed record TestIndex(CardIndex Index, CardTexts Texts)
{
    public Card this[string name] => Index.Cards.Single(c => c.Name == name);
}

/// <summary>Builds small indexes from hand-written cards.</summary>
public static class Synthetic
{
    public static ProcessedCard Card(
        string name,
        string cost,
        string typeLine,
        string oracle = "",
        string? identity = null,
        int power = -1,
        int toughness = -1,
        int rank = 0,
        string? produced = null,
        string set = "tst",
        string number = "1",
        FaceData[]? faces = null,
        Layout layout = Layout.Normal,
        int? effectiveMv = null,
        Rarity rarity = Rarity.Common,
        bool onArena = true,
        int legal = -1)
    {
        var mc = ManaCost.Parse(cost);
        var colors = mc.Colors;
        var types = TypeLineParser.ParseTypes(typeLine);
        if (layout is Layout.Transform or Layout.ModalDfc) types |= CardType.HasBackFace;
        var faceList = faces ?? [new FaceData { Name = name, ManaCost = cost, TypeLine = typeLine, OracleText = oracle, Power = power, Toughness = toughness, Colors = colors }];
        if (legal < 0)
        {
            legal = 0;
            foreach (var f in Formats.All) legal |= Formats.LegalBit(f);
        }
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
            Rarity = rarity,
            Power = power,
            Toughness = toughness,
            EdhrecRank = rank,
            Layout = layout,
            Faces = faceList,
            CanonicalPrintingId = StableGuid("printing:" + name),
            Set = set,
            CollectorNumber = number,
            ImageSmall = null,
            ArenaRarity = onArena ? (int)rarity : -1,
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

    /// <summary>The cards (and the five basics) written into an index document and loaded, as the data build writes them.</summary>
    public static CardIndex Index(params ProcessedCard[] cards) => Build(cards).Index;

    /// <summary>The index of the cards with their rules text, in the index's card order.</summary>
    public static TestIndex Build(params ProcessedCard[] cards)
    {
        var all = cards.Concat(Basics()).OrderBy(c => c.Name, StringComparer.Ordinal).ToList();
        var meta = new IndexMeta { Version = "test", Formats = Formats.Keys, CardCount = all.Count };
        var doc = IndexWriter.ToDocument(all);
        doc.Version = "test";
        return new TestIndex(CardIndex.Build(doc, meta), IndexWriter.Texts(all));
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
