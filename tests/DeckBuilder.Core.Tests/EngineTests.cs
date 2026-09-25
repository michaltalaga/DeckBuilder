using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Assembly;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.Core.Reporting;
using DeckBuilder.Core.Workflow;
using DeckBuilder.DataBuild.Build;

namespace DeckBuilder.Core.Tests;

/// <summary>A small black/white aristocrats pool built from real rule tagging.</summary>
public static class AristocratsPool
{
    public static ProcessedCard[] Cards() =>
    [
        Synthetic.Card("Viscera Seer", "{B}", "Creature — Vampire Wizard", "Sacrifice a creature: Scry 1.", power: 1, toughness: 1, rank: 200),
        Synthetic.Card("Bloodthrone Vampire", "{1}{B}", "Creature — Vampire", "Sacrifice a creature: Bloodthrone Vampire gets +2/+2 until end of turn.", power: 1, toughness: 1, rank: 3000),
        Synthetic.Card("Carrion Feeder", "{1}{B}", "Creature — Zombie", "Carrion Feeder can't block.\nWhenever a creature dies, put a +1/+1 counter on Carrion Feeder.", power: 1, toughness: 1, rank: 4000),
        Synthetic.Card("Blood Artist", "{1}{B}", "Creature — Vampire", "Whenever Blood Artist or another creature dies, target player loses 1 life and you gain 1 life.", power: 0, toughness: 1, rank: 150),
        Synthetic.Card("Zulaport Cutthroat", "{1}{B}", "Creature — Human Rogue Ally", "Whenever Zulaport Cutthroat or another creature you control dies, each opponent loses 1 life and you gain 1 life.", power: 1, toughness: 1, rank: 180),
        Synthetic.Card("Doomed Dissenter", "{1}{B}", "Creature — Human", "When Doomed Dissenter dies, create a 2/2 black Zombie creature token.", power: 1, toughness: 1, rank: 5000),
        Synthetic.Card("Gravecrawler", "{B}", "Creature — Zombie", "Gravecrawler can't block.\nYou may cast Gravecrawler from your graveyard as long as you control a Zombie.", power: 2, toughness: 1, rank: 900),
        Synthetic.Card("Doom Blade", "{1}{B}", "Instant", "Destroy target nonblack creature.", rank: 300),
        Synthetic.Card("Bone Splinters", "{B}", "Sorcery", "As an additional cost to cast this spell, sacrifice a creature.\nDestroy target creature.", rank: 2500),
        Synthetic.Card("Village Rites", "{B}", "Instant", "As an additional cost to cast this spell, sacrifice a creature.\nDraw two cards.", rank: 400),
        Synthetic.Card("Sign in Blood", "{B}{B}", "Sorcery", "Target player draws two cards and loses 2 life.", rank: 700),
        Synthetic.Card("Gray Merchant of Asphodel", "{3}{B}{B}", "Creature — Zombie", "When Gray Merchant of Asphodel enters, each opponent loses X life, where X is your devotion to black. You gain life equal to the life lost this way.", power: 2, toughness: 4, rank: 250),
        Synthetic.Card("Vampire Nighthawk", "{1}{B}{B}", "Creature — Vampire Shaman", "", keywords: ["Flying", "Deathtouch", "Lifelink"], power: 2, toughness: 3, rank: 350),
        Synthetic.Card("Wrath of God", "{2}{W}{W}", "Sorcery", "Destroy all creatures. They can't be regenerated.", rank: 100),
        Synthetic.Card("Cartel Aristocrat", "{W}{B}", "Creature — Human Advisor", "Sacrifice another creature: Cartel Aristocrat gains protection from the color of your choice until end of turn.", identity: "WB", power: 2, toughness: 2, rank: 800),
        Synthetic.Card("Orzhov Basilica", "", "Land", "Orzhov Basilica enters tapped.\nWhen Orzhov Basilica enters, return a land you control to its owner's hand.\n{T}: Add {W}{B}.", identity: "WB", produced: "WB", rank: 600),
        Synthetic.Card("Big Dumb Beast", "{5}{B}{B}", "Creature — Beast", "", power: 7, toughness: 7, rank: 9000),
    ];

    public static (string, int)[] Owned() =>
    [
        ("Viscera Seer", 4), ("Bloodthrone Vampire", 4), ("Carrion Feeder", 4), ("Blood Artist", 4), ("Zulaport Cutthroat", 3),
        ("Doomed Dissenter", 4), ("Gravecrawler", 4), ("Doom Blade", 4), ("Bone Splinters", 4), ("Village Rites", 4), ("Sign in Blood", 4),
        ("Gray Merchant of Asphodel", 2), ("Vampire Nighthawk", 3), ("Wrath of God", 2), ("Cartel Aristocrat", 4), ("Orzhov Basilica", 2),
        ("Big Dumb Beast", 4), ("Swamp", 30),
    ];
}

public class TaggingThroughIndexTests
{
    [Fact]
    public void RealRulesTagTheSyntheticCards()
    {
        var index = Synthetic.Index(AristocratsPool.Cards());
        Assert.True(index.TryGetTagId("sac-outlet", out var sac));
        Assert.True(index.TryGetTagId("dies-trigger", out var dies));
        Assert.True(index.TryGetTagId("drain", out var drain));
        Assert.True(index.TryGetTagId("removal-creature", out var removal));
        Assert.True(index.TryGetTagId("board-wipe", out var wipe));
        Assert.True(index.TryGetTagId("token-maker", out var tokens));
        Assert.True(index.TryGetTagId("self-dies-value", out var selfDies));
        Assert.True(index.TryGetTagId("card-draw", out var draw));
        Assert.True(index.TryGetTagId("lifegain", out var lifegain));
        Assert.True(index.TryGetTagId("evasive", out var evasive));

        Card C(string name) => index.FindByName(Matching.NameKey.Normalize(name))[0];
        Assert.True(C("Viscera Seer").HasTag(sac));
        Assert.True(C("Cartel Aristocrat").HasTag(sac));
        Assert.False(C("Bone Splinters").HasTag(sac));
        Assert.True(C("Blood Artist").HasTag(dies));
        Assert.True(C("Blood Artist").HasTag(drain));
        Assert.True(C("Zulaport Cutthroat").HasTag(dies));
        Assert.True(C("Carrion Feeder").HasTag(dies));
        Assert.True(C("Doom Blade").HasTag(removal));
        Assert.True(C("Bone Splinters").HasTag(removal));
        Assert.True(C("Wrath of God").HasTag(wipe));
        Assert.False(C("Wrath of God").HasTag(removal));
        Assert.True(C("Doomed Dissenter").HasTag(tokens));
        Assert.True(C("Doomed Dissenter").HasTag(selfDies));
        Assert.True(C("Village Rites").HasTag(draw));
        Assert.False(C("Sign in Blood").HasTag(draw));
        Assert.True(C("Vampire Nighthawk").HasTag(lifegain));
        Assert.True(C("Vampire Nighthawk").HasTag(evasive));
        Assert.True(C("Gray Merchant of Asphodel").HasTag(drain));
        Assert.Equal(Role.Removal, C("Doom Blade").Roles & Role.Removal);
        Assert.Equal(Role.CheapInteraction, C("Doom Blade").Roles & Role.CheapInteraction);
        Assert.Equal(Role.CheapCreature, C("Viscera Seer").Roles & Role.CheapCreature);
        Assert.Equal(Role.Finisher, C("Big Dumb Beast").Roles & Role.Finisher);
        Assert.Equal(Role.ManaFixing, C("Orzhov Basilica").Roles & Role.ManaFixing);
    }
}

public class EngineTests
{
    private static (CardIndex Index, Collection Collection, DeckEngine Engine) Setup()
    {
        var index = Synthetic.Index(AristocratsPool.Cards());
        var collection = Synthetic.Collection(index, AristocratsPool.Owned());
        return (index, collection, new DeckEngine(index));
    }

    [Fact]
    public void PlansMonoAndTwoColorUnits()
    {
        var (_, _, engine) = Setup();
        var ids = engine.Units.Select(u => u.Id).ToList();
        Assert.Contains("sacrifice-B", ids);
        Assert.Contains("sacrifice-WB", ids);
        Assert.Contains("sacrifice-BR", ids);
        Assert.DoesNotContain("sacrifice-WBR", ids);
        // Themes come from the cards: the pool's Zombies and the Zombie that rewards them make a tribe.
        Assert.Contains("typal-zombie-B", ids);
        Assert.All(engine.Units, u => Assert.NotNull(u.Archetype.Theme));
    }

    [Fact]
    public void PlansThemesInEveryColorAndPair()
    {
        var (_, _, engine) = Setup();
        var sacrifice = engine.Units.Where(u => u.Archetype.Id == "sacrifice").ToList();
        Assert.Equal(5 + 10, sacrifice.Count);
        Assert.Contains(sacrifice, u => u.Id == "sacrifice-UB");
        Assert.Contains(sacrifice, u => u.Id == "sacrifice-RG");
        // Every color of such a unit is core: no splash, so no double-pip penalty.
        Assert.All(sacrifice, u => Assert.Equal(Color.None, u.SecondaryColors));
    }

    [Fact]
    public void SacrificeThemePassesItsGateAndThemesWithoutPayoffsDoNotExist()
    {
        var (index, collection, engine) = Setup();
        var result = engine.AnalyzeAll(collection, null);
        Assert.Contains(result.Ranked, r => r.Unit.Id == "sacrifice-B" && r.PassesGate);
        Assert.True(result.Synergy["sacrifice-B"] > 0, MarkdownReportRenderer.RenderRanking(result.Ranked, index, Language.En, result.Synergy));
        // Nothing in the pool rewards gaining life, so there is no lifegain theme at all.
        Assert.DoesNotContain(engine.Units, u => u.Archetype.Id == "lifegain");
    }

    [Fact]
    public void BuildsAValidSixtyCardDeck()
    {
        var (index, collection, engine) = Setup();
        var feasibility = engine.Score(engine.Units.First(u => u.Id == "sacrifice-B"), collection, null);
        var deck = engine.Build(feasibility, null);

        Assert.Equal(60, deck.TotalCards);
        Assert.InRange(deck.LandCount, 22, 24);
        Assert.All(deck.Spells, e => Assert.InRange(e.Copies, 1, 4));
        Assert.All(deck.Spells, e => Assert.True(e.Copies <= e.Owned!.Quantity, e.Card.Name));
        Assert.All(deck.Spells, e => Assert.True(Colors.IsSubsetOf(e.Card.Identity, Color.B), e.Card.Name));
        Assert.DoesNotContain(deck.Spells, e => e.Card.Name == "Wrath of God");
        Assert.DoesNotContain(deck.Spells, e => e.Card.Name == "Cartel Aristocrat");
        Assert.Equal(4, deck.Spells.First(e => e.Card.Name == "Viscera Seer").Copies);
        Assert.Equal(3, deck.Spells.First(e => e.Card.Name == "Zulaport Cutthroat").Copies);
        Assert.Equal(deck.LandCount, deck.Basics[Color.B]);
        Assert.All(deck.Spells, e => Assert.Equal(e.Copies, e.Picks.Count));
        var memberQuota = deck.QuotaStatus.First(q => q.Quota.Key == "tag:theme:sacrifice");
        Assert.True(memberQuota.Have >= memberQuota.Quota.Min);
        Assert.True(deck.Coherence.Total > 0);
        Assert.DoesNotContain(deck.Warnings, w => w.Kind == WarningKind.PaddedWithBasics);
    }

    [Fact]
    public void TwoColorVariantUsesDualLandsAndSplitsBasics()
    {
        var (index, collection, engine) = Setup();
        var feasibility = engine.Score(engine.Units.First(u => u.Id == "sacrifice-WB"), collection, null);
        var deck = engine.Build(feasibility, null);
        Assert.Equal(60, deck.TotalCards);
        Assert.Contains(deck.NonbasicLands, e => e.Card.Name == "Orzhov Basilica" && e.Copies == 2);
        Assert.Contains(deck.Spells, e => e.Card.Name == "Cartel Aristocrat");
        Assert.True(deck.Basics[Color.W] >= 1, "white pips need white sources");
        Assert.True(deck.SourcesFor(Color.W) >= 3);
        Assert.Equal(deck.LandCount, deck.NonbasicLandCopies + deck.BasicCopies);
    }

    [Fact]
    public void OutputIsDeterministicAndIndependentOfRowOrder()
    {
        var index = Synthetic.Index(AristocratsPool.Cards());
        var engine = new DeckEngine(index);
        var unit = engine.Units.First(u => u.Id == "sacrifice-B");

        var owned = AristocratsPool.Owned();
        var collectionA = Synthetic.Collection(index, owned);
        var deckA = engine.Build(engine.Score(unit, collectionA, null), null);
        var deckA2 = engine.Build(engine.Score(unit, collectionA, null), null);
        var shuffled = owned.Reverse().ToArray();
        var collectionB = Synthetic.Collection(index, shuffled);
        var deckB = engine.Build(engine.Score(unit, collectionB, null), null);

        var exportA = DeckExporter.Export(deckA, ExportFormat.Moxfield);
        Assert.Equal(exportA, DeckExporter.Export(deckA2, ExportFormat.Moxfield));
        Assert.Equal(exportA, DeckExporter.Export(deckB, ExportFormat.Moxfield));
        Assert.Equal(MarkdownReportRenderer.Render(deckA, index, Language.Pl), MarkdownReportRenderer.Render(deckB, index, Language.Pl));
    }

    [Fact]
    public void PadsWithBasicsWhenThePoolIsThin()
    {
        var index = Synthetic.Index(AristocratsPool.Cards());
        var collection = Synthetic.Collection(index, ("Viscera Seer", 4), ("Blood Artist", 4), ("Carrion Feeder", 2), ("Bloodthrone Vampire", 1), ("Doomed Dissenter", 1));
        var engine = new DeckEngine(index);
        var unit = engine.Units.First(u => u.Id == "sacrifice-B");
        var feasibility = engine.Score(unit, collection, null);
        Assert.True(feasibility.PassesGate);
        var deck = engine.Build(feasibility, null);
        Assert.Equal(60, deck.TotalCards);
        Assert.Contains(deck.Warnings, w => w.Kind == WarningKind.PaddedWithBasics);
        Assert.Contains(deck.Warnings, w => w.Kind == WarningKind.UnmetQuota);
    }

    [Fact]
    public void FormatFilterRemovesIllegalCards()
    {
        var cards = AristocratsPool.Cards();
        var index = Synthetic.Index(cards);
        var collection = Synthetic.Collection(index, AristocratsPool.Owned());
        var engine = new DeckEngine(index);
        var unit = engine.Units.First(u => u.Id == "sacrifice-B");
        var feasibility = engine.Score(unit, collection, Format.Modern);
        var deck = engine.Build(feasibility, Format.Modern);
        Assert.Equal(60, deck.TotalCards);
    }

    [Fact]
    public void ExportsEveryPasteFormat()
    {
        var (_, collection, engine) = Setup();
        var deck = engine.Build(engine.Score(engine.Units.First(u => u.Id == "sacrifice-B"), collection, null), null);
        var moxfield = DeckExporter.Export(deck, ExportFormat.Moxfield);
        var archidekt = DeckExporter.Export(deck, ExportFormat.Archidekt);
        Assert.Contains("4 Viscera Seer (TST) 1", moxfield);
        Assert.Contains("4x Viscera Seer (tst)", archidekt);
        Assert.Contains($"{deck.Basics[Color.B]} Swamp", moxfield);
        var total = moxfield.Split('\n', StringSplitOptions.RemoveEmptyEntries).Sum(l => int.Parse(l.Split(' ')[0]));
        Assert.Equal(60, total);

        // Arena: a "Deck" section of "4 Name" lines, without sets.
        var arena = DeckExporter.Export(deck, ExportFormat.Arena).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Deck", arena[0]);
        Assert.Contains("4 Viscera Seer", arena);
        Assert.Contains($"{deck.Basics[Color.B]} Swamp", arena);
        Assert.DoesNotContain(arena, l => l.Contains('('));
        Assert.Equal(60, arena.Skip(1).Sum(l => int.Parse(l.Split(' ')[0])));
    }

    [Fact]
    public void NamesMultiFaceCardsTheWayArenaDoes()
    {
        static FaceData Face(string name, string cost, string typeLine)
            => new() { Name = name, ManaCost = cost, TypeLine = typeLine, OracleText = "", Power = -1, Toughness = -1, Colors = ManaCost.Parse(cost).Colors };
        var index = Synthetic.Index(
            Synthetic.Card("Fire // Ice", "{1}{R}", "Instant // Instant", identity: "UR", layout: Layout.Split,
                faces: [Face("Fire", "{1}{R}", "Instant"), Face("Ice", "{1}{U}", "Instant")]),
            Synthetic.Card("Bonecrusher Giant // Stomp", "{2}{R}", "Creature — Giant // Instant — Adventure", layout: Layout.Adventure,
                faces: [Face("Bonecrusher Giant", "{2}{R}", "Creature — Giant"), Face("Stomp", "{1}{R}", "Instant — Adventure")]),
            Synthetic.Card("Delver of Secrets // Insectile Aberration", "{U}", "Creature — Human Wizard // Creature — Human Insect", layout: Layout.Transform,
                faces: [Face("Delver of Secrets", "{U}", "Creature — Human Wizard"), Face("Insectile Aberration", "", "Creature — Human Insect")]));
        string Arena(string name) => DeckExporter.ArenaName(index.Cards.Single(c => c.Name == name));

        Assert.Equal("Fire // Ice", Arena("Fire // Ice"));
        Assert.Equal("Bonecrusher Giant", Arena("Bonecrusher Giant // Stomp"));
        Assert.Equal("Delver of Secrets", Arena("Delver of Secrets // Insectile Aberration"));
        Assert.Equal("Swamp", Arena("Swamp"));
    }
}

public class CurveAndManaBaseTests
{
    [Fact]
    public void ScalesTheCurveToTheSlotCount()
    {
        CurveTarget[] curve = [new() { Bucket = "1", Count = 6 }, new() { Bucket = "2", Count = 12 }, new() { Bucket = "3", Count = 9 }, new() { Bucket = "4", Count = 6 }, new() { Bucket = "5+", Count = 3 }];
        var target = DeckAssembler.ScaleCurve(curve, 37);
        Assert.Equal(37, target.Sum());
        Assert.Equal(0, target[0]);
        Assert.True(target[2] > target[1]);
        Assert.Equal(37, DeckAssembler.ScaleCurve(curve, 37).Sum());
    }

    [Fact]
    public void BucketsXSpellsAtTheConfiguredValue()
    {
        var index = Synthetic.Index(Synthetic.Card("Fireball", "{X}{R}", "Sorcery", "Fireball deals X damage divided evenly."));
        var card = index.FindByName("fireball")[0];
        Assert.Equal(3, DeckAssembler.BucketOf(card, 3));
    }
}
