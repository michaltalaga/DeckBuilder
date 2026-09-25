using DeckBuilder.Core.Assembly;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Model;
using DeckBuilder.Core.Reporting;
using DeckBuilder.Core.Workflow;
using DeckBuilder.DataBuild.Build;

namespace DeckBuilder.Core.Tests;

public class RatingIndexTests
{
    [Fact]
    public void TheIndexCarriesRatingsThroughTheBinaryFormat()
    {
        var cards = AristocratsPool.Cards();
        cards[0].Rated(7, 3);
        var doc = IndexWriter.ToDocument(cards, []);
        var read = IndexBinary.Read(IndexBinary.Write(doc));
        Assert.Equal(doc.Rating, read.Rating);

        var meta = new IndexMeta { Tags = Synthetic.Config.Tags, Rules = Synthetic.Config.Rules, Archetypes = [], Settings = Synthetic.Config.Settings };
        var index = CardIndex.Build(read, meta);
        Assert.True(index.HasRatings);
        Assert.Equal(7, index.Cards.Single(c => c.Name == cards[0].Name).Rating);
        Assert.All(index.Cards.Where(c => c.Name != cards[0].Name), c => Assert.False(c.IsRated));
    }
}

public class SynergyTests
{
    private static (CardIndex Index, DeckEngine Engine, Matching.Collection Collection) Cats(params ProcessedCard[] extra)
    {
        var index = Synthetic.Index(CatPool.Cards().Concat(extra).ToArray());
        var collection = Synthetic.Collection(index, CatPool.Owned().Concat(extra.Select(c => (c.Name, 4))).ToArray());
        return (index, new DeckEngine(index), collection);
    }

    [Fact]
    public void CardsLinkToTheThemesTheyTakePartIn()
    {
        var (index, _, _) = Cats();
        var cats = index.Themes.ToList().FindIndex(t => t.Id == "typal-cat");
        Card C(string name) => index.FindByName(Matching.NameKey.Normalize(name))[0];
        Assert.Contains(new ThemeLink(cats, Payoff: false), C("Savannah Lions").ThemeLinks);
        Assert.Contains(new ThemeLink(cats, Payoff: true), C("Regal Caracal").ThemeLinks);
        Assert.Contains(new ThemeLink(cats, Payoff: false), C("Regal Caracal").ThemeLinks);
        Assert.Empty(C("Swift Justice").ThemeLinks);
    }

    [Fact]
    public void SynergyCountsTheMemberAndPayoffPairsOfTheDeck()
    {
        var (index, engine, collection) = Cats();
        var deck = engine.Build(engine.Score(engine.Units.First(u => u.Id == "typal-cat-W"), collection, null), null);

        // Every link counted from both ends, without a card rewarding itself.
        var pairs = 0L;
        foreach (var e in deck.Spells)
            foreach (var l in e.Card.ThemeLinks)
            {
                var others = deck.Spells.Where(o => o.Card.ThemeLinks.Contains(new ThemeLink(l.Theme, !l.Payoff))).Sum(o => o.Copies);
                if (e.Card.ThemeLinks.Contains(new ThemeLink(l.Theme, !l.Payoff))) others -= e.Copies;
                pairs += (long)e.Copies * Math.Max(0, others);
            }
        var perCard = pairs / (double)deck.SpellCopies;
        Assert.True(perCard > 0);
        Assert.Equal(Math.Round(perCard, 1), deck.LinksPerCard);
        Assert.Equal(Math.Round(100 * perCard / (perCard + index.Meta.Settings.Assembly.SynergyHalf), 1), deck.Synergy);

        var caracal = deck.Spells.Single(e => e.Card.Name == "Regal Caracal");
        Assert.StartsWith("rewards ", Texts.EntryReason(caracal, index, Language.En));
        Assert.Contains("Cats", Texts.EntryReason(caracal, index, Language.En));
        var lions = deck.Spells.Single(e => e.Card.Name == "Savannah Lions");
        Assert.Matches(@"^Cats: \d+ payoffs", Texts.EntryReason(lions, index, Language.En));
    }

    [Fact]
    public void CardsThatWorkWithTheDeckGoInBeforeCardsThatDoNot()
    {
        // A lifegain payoff that is no Cat: it links to the deck's lifelink Cats once Regal Caracal gives them lifelink... and to
        // every lifegain card the deck has. Swift Justice links to nothing and may only fill what is left.
        var healer = Synthetic.Card("Healer of the Pride", "{3}{W}", "Creature — Human Cleric", "Whenever another creature you control enters, you gain 2 life.", power: 2, toughness: 3);
        var pridemate = Synthetic.Card("Ajani's Pridemate", "{1}{W}", "Creature — Cat Soldier", "Whenever you gain life, put a +1/+1 counter on Ajani's Pridemate.", power: 2, toughness: 2);
        var (_, engine, collection) = Cats(healer, pridemate);
        var deck = engine.Build(engine.Score(engine.Units.First(u => u.Id == "typal-cat-W"), collection, null), null);

        var linked = deck.Spells.Where(e => e.Links.Count > 0).ToList();
        var unlinked = deck.Spells.Where(e => e.Links.Count == 0 && e.Fit <= 0).ToList();
        Assert.Contains(linked, e => e.Card.Name == "Ajani's Pridemate");
        if (unlinked.Count > 0)
            Assert.All(linked, e => Assert.Equal(Math.Min(4, e.Owned!.Quantity), e.Copies));
    }

    [Fact]
    public void RanksBySynergyAndDropsPairsThatBarelyUseTheirSecondColor()
    {
        var index = Synthetic.Index(AristocratsPool.Cards());
        var engine = new DeckEngine(index);
        var result = engine.AnalyzeAll(Synthetic.Collection(index, AristocratsPool.Owned()), null, eagerLimit: 1);

        var buildable = result.Ranked.Where(r => r.PassesGate).ToList();
        Assert.NotEmpty(buildable);
        var synergy = buildable.Select(r => result.Synergy[r.Unit.Id]).ToList();
        Assert.Equal(synergy.OrderByDescending(s => s), synergy);
        Assert.All(synergy, s => Assert.True(s > 0));
        var eager = Assert.Single(result.Decks);
        Assert.Equal(buildable[0].Unit.Id, eager.Key);

        // Only Cartel Aristocrat is white: the WB deck is the mono-black one with white lands.
        Assert.Contains("sacrifice-WB", result.Merged);
        Assert.DoesNotContain(result.Ranked, r => r.Unit.Id == "sacrifice-WB");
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
        var deck = engine.Build(engine.Score(engine.Units.First(u => u.Id == "sacrifice-WB"), Synthetic.Collection(index, owned), null), null);

        Assert.True(index.TryGetTagId("enters-tapped", out var tapped));
        var tappedCopies = deck.NonbasicLands.Where(e => e.Card.HasTag(tapped)).Sum(e => e.Copies);
        Assert.Equal(index.Meta.Settings.Assembly.MaxTappedLands, tappedCopies);
        Assert.Equal(4, deck.NonbasicLands.Single(e => e.Card.Name == "Caves of Koilos").Copies);
        Assert.Equal(60, deck.TotalCards);
    }
}
