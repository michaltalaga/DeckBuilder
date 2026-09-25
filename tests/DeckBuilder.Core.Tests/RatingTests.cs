using DeckBuilder.Core.Assembly;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Model;
using DeckBuilder.Core.Reporting;
using DeckBuilder.Core.Workflow;
using DeckBuilder.DataBuild.Build;

namespace DeckBuilder.Core.Tests;

public class RatingTests
{
    /// <summary>The aristocrats pool, every card rated: fit 5 everywhere unless named.</summary>
    private static CardIndex RatedIndex(params (string Card, string Archetype, int Fit)[] overrides)
    {
        var cards = AristocratsPool.Cards();
        foreach (var card in cards)
        {
            var fits = overrides.Where(o => o.Card == card.Name).Select(o => (o.Archetype, o.Fit)).ToArray();
            card.Rated(5, 5, fits);
        }
        return Synthetic.Index(cards);
    }

    [Fact]
    public void LoadsRatingsInMetaArchetypeOrder()
    {
        var index = RatedIndex(("Blood Artist", "aristocrats", 10));
        var artist = index.FindByName("blood artist")[0];
        var aristocrats = index.Meta.Archetypes.Single(a => a.Id == "aristocrats");
        Assert.True(index.HasRatings);
        Assert.Equal(5, artist.Rating);
        Assert.Equal(10, artist.FitFor(aristocrats.Ordinal));
        Assert.False(index.FindByName("swamp")[0].IsRated);
    }

    [Fact]
    public void BinaryIndexKeepsRatingsAndMapsReorderedColumns()
    {
        var cards = AristocratsPool.Cards();
        cards[0].Rated(7, 3, ("aristocrats", 9));
        var ids = Synthetic.Config.Archetypes.Select(a => a.Id).Reverse().ToArray();
        var doc = IndexWriter.ToDocument(cards, ids);
        var read = IndexBinary.Read(IndexBinary.Write(doc));
        Assert.Equal(doc.Rating, read.Rating);
        Assert.Equal(doc.FitKeys, read.FitKeys);
        Assert.Equal(doc.Fit, read.Fit);

        var meta = new IndexMeta { Tags = Synthetic.Config.Tags, Rules = Synthetic.Config.Rules, Archetypes = Synthetic.Config.Archetypes, Settings = Synthetic.Config.Settings };
        var index = CardIndex.Build(read, meta);
        var card = index.Cards.Single(c => c.Name == cards[0].Name);
        Assert.Equal(7, card.Rating);
        Assert.Equal(9, card.FitFor(meta.Archetypes.Single(a => a.Id == "aristocrats").Ordinal));
        Assert.Equal(3, card.FitFor(meta.Archetypes.Single(a => a.Id == "control").Ordinal));
        Assert.All(index.Cards.Where(c => c.Name != cards[0].Name), c => Assert.False(c.IsRated));
    }

    [Fact]
    public void RatedFitDecidesThePicks()
    {
        // Big Dumb Beast matches nothing aristocrats wants; Vampire Nighthawk is on plan by selectors. The ratings say the opposite.
        var index = RatedIndex(("Big Dumb Beast", "aristocrats", 9), ("Vampire Nighthawk", "aristocrats", 0));
        var engine = new DeckEngine(index);
        var collection = Synthetic.Collection(index, AristocratsPool.Owned());
        var deck = engine.Build(engine.Score(engine.Units.First(u => u.Id == "aristocrats-B"), collection, null), null);

        Assert.Equal(60, deck.TotalCards);
        var beast = deck.Spells.Single(e => e.Card.Name == "Big Dumb Beast");
        Assert.Equal(9, beast.RatedFit);
        Assert.DoesNotContain(deck.Spells, e => e.Card.Name == "Vampire Nighthawk");
        Assert.StartsWith("fit 9/10, strength 5/10", Texts.EntryReason(beast, index, Language.En));
    }

    [Fact]
    public void StrengthIsTheAverageFitOfTheNonlandSlots()
    {
        var index = RatedIndex();
        var engine = new DeckEngine(index);
        var collection = Synthetic.Collection(index, AristocratsPool.Owned());
        var deck = engine.Build(engine.Score(engine.Units.First(u => u.Id == "aristocrats-B"), collection, null), null);
        Assert.Equal(50.0, deck.Strength);
    }

    [Fact]
    public void RanksByStrengthAndDropsPairsThatBarelyUseTheirSecondColor()
    {
        var index = RatedIndex(("Viscera Seer", "aristocrats", 10), ("Blood Artist", "aristocrats", 10), ("Zulaport Cutthroat", "aristocrats", 10));
        var engine = new DeckEngine(index);
        var collection = Synthetic.Collection(index, AristocratsPool.Owned());
        var result = engine.AnalyzeAll(collection, null);

        // The pool holds one buildable strategy; its color variants are all the same black cards.
        var buildable = result.Ranked.Where(r => r.PassesGate).ToList();
        Assert.Equal(["aristocrats-B"], buildable.Select(r => r.Unit.Id));
        Assert.Equal(result.Decks["aristocrats-B"].Strength, result.Strength["aristocrats-B"]);
        Assert.True(result.Strength["aristocrats-B"] > 50);
        Assert.NotEmpty(result.Decks["aristocrats-B"].Spells.SelectMany(e => e.Picks).SelectMany(p => p.RunnersUp));
        Assert.Empty(engine.AnalyzeAll(collection, null, eagerLimit: 0).Decks);

        // Only Cartel Aristocrat is white: the WB deck is the mono-black one with white lands.
        Assert.Contains("aristocrats-WB", result.Merged);
        Assert.DoesNotContain(result.Ranked, r => r.Unit.Id == "aristocrats-WB");
    }
}

public class ManaBaseRulesTests
{
    [Fact]
    public void CapsLandsThatEnterTapped()
    {
        var cards = AristocratsPool.Cards().Concat(
        [
            Synthetic.Card("Orzhov Guildgate", "", "Land — Gate", "Orzhov Guildgate enters tapped.\n{T}: Add {W} or {B}.", identity: "WB", produced: "WB"),
            Synthetic.Card("Scoured Barrens", "", "Land", "Scoured Barrens enters tapped.\nWhen Scoured Barrens enters, you gain 1 life.\n{T}: Add {W} or {B}.", identity: "WB", produced: "WB"),
            Synthetic.Card("Caves of Koilos", "", "Land", "{T}: Add {C}.\n{T}: Add {W} or {B}. Caves of Koilos deals 1 damage to you.", identity: "WB", produced: "WB"),
        ]).ToArray();
        var index = Synthetic.Index(cards);
        var owned = AristocratsPool.Owned().Concat([("Orzhov Guildgate", 4), ("Scoured Barrens", 4), ("Caves of Koilos", 4), ("Plains", 30)]).ToArray();
        var engine = new DeckEngine(index);
        var deck = engine.Build(engine.Score(engine.Units.First(u => u.Id == "aristocrats-WB"), Synthetic.Collection(index, owned), null), null);

        Assert.True(index.TryGetTagId("enters-tapped", out var tapped));
        var tappedCopies = deck.NonbasicLands.Where(e => e.Card.HasTag(tapped)).Sum(e => e.Copies);
        Assert.Equal(index.Meta.Settings.Assembly.MaxTappedLands, tappedCopies);
        Assert.Equal(4, deck.NonbasicLands.Single(e => e.Card.Name == "Caves of Koilos").Copies);
        Assert.Equal(60, deck.TotalCards);
    }
}
