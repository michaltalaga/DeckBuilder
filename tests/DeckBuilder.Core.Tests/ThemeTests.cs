using DeckBuilder.Core.Index;
using DeckBuilder.Core.Model;
using DeckBuilder.Core.Reporting;
using DeckBuilder.Core.Workflow;
using DeckBuilder.DataBuild.Build;

namespace DeckBuilder.Core.Tests;

/// <summary>A white Cat pool: Cats, a Cat lord, a Cat token maker, a changeling and cards that only look like Cats.</summary>
public static class CatPool
{
    public static ProcessedCard[] Cards() =>
    [
        Synthetic.Card("Savannah Lions", "{W}", "Creature — Cat", power: 2, toughness: 1),
        Synthetic.Card("Leonin Skyhunter", "{W}{W}", "Creature — Cat Knight", keywords: ["Flying"], power: 2, toughness: 2),
        Synthetic.Card("Prowling Serpopard", "{1}{W}", "Creature — Cat Snake", power: 2, toughness: 2),
        Synthetic.Card("Pouncing Lynx", "{1}{W}", "Creature — Cat", power: 2, toughness: 1),
        Synthetic.Card("Regal Caracal", "{3}{W}{W}", "Creature — Cat", "Other Cats you control get +1/+1 and have lifelink.\nWhen Regal Caracal enters, create two 1/1 white Cat creature tokens with lifelink.", power: 3, toughness: 3),
        Synthetic.Card("Cat Collector", "{2}{W}", "Creature — Human Citizen", "Whenever Cat Collector attacks, create a 1/1 white Cat creature token.", power: 2, toughness: 2),
        Synthetic.Card("Arahbo, Roar of the World", "{3}{W}", "Legendary Creature — Cat Avatar", "At the beginning of combat on your turn, another target Cat you control gets +3/+3 until end of turn.", power: 5, toughness: 5),
        Synthetic.Card("Shapeshifting Mimic", "{2}{W}", "Creature — Shapeshifter", keywords: ["Changeling"], power: 2, toughness: 2),
        Synthetic.Card("Catapult Captain", "{2}{W}", "Creature — Human Soldier", "Whenever Catapult Captain attacks, it deals 1 damage to any target.", power: 2, toughness: 2),
        Synthetic.Card("Gingerbread Cat", "{2}", "Artifact — Food", "{2}, {T}, Sacrifice this artifact: You gain 3 life."),
        Synthetic.Card("Cookie Golem", "{3}", "Artifact Creature — Food Golem", power: 2, toughness: 2),
        Synthetic.Card("Picnic Basket", "{1}", "Artifact — Food", "{2}, {T}, Sacrifice this artifact: You gain 3 life."),
        Synthetic.Card("Leonin Totem", "{1}{W}", "Kindred Enchantment — Cat Aura", "Enchant creature\nEnchanted creature gets +1/+1."),
        Synthetic.Card("Swift Justice", "{W}", "Instant", "Target creature gets +1/+0 and gains first strike until end of turn."),
    ];

    public static (string, int)[] Owned() => Cards().Select(c => (c.Name, 4)).Append(("Plains", 30)).ToArray();
}

public class ThemeTests
{
    private static Card C(CardIndex index, string name) => index.FindByName(Matching.NameKey.Normalize(name))[0];

    private static (int Member, int Payoff) Tags(CardIndex index, string theme)
    {
        Assert.True(index.TryGetTagId("theme:" + theme, out var member), theme);
        Assert.True(index.TryGetTagId("theme:" + theme + ":payoff", out var payoff), theme);
        return (member, payoff);
    }

    [Fact]
    public void CreatureTypesBecomeTribesWithMembersAndPayoffs()
    {
        var index = Synthetic.Index(CatPool.Cards());
        var (member, payoff) = Tags(index, "typal-cat");
        var cats = index.Meta.Archetypes.Single(a => a.Id == "typal-cat");
        Assert.Equal("Cats", cats.Name.En);
        Assert.Equal("typal", cats.Theme!.Kind);

        Assert.True(C(index, "Savannah Lions").HasTag(member));
        Assert.True(C(index, "Shapeshifting Mimic").HasTag(member));
        Assert.True(C(index, "Leonin Totem").HasTag(member));
        Assert.True(C(index, "Cat Collector").HasTag(member));
        Assert.False(C(index, "Cat Collector").HasTag(payoff));
        Assert.True(C(index, "Regal Caracal").HasTag(payoff));
        Assert.True(C(index, "Arahbo, Roar of the World").HasTag(payoff));
        // Its own name mentions "Cat"; its rules text does not name the type.
        Assert.False(C(index, "Catapult Captain").HasTag(payoff));
        Assert.False(C(index, "Savannah Lions").HasTag(payoff));
    }

    [Fact]
    public void SpellSubtypesAndNonCreatureSubtypesAreNotTribes()
    {
        var index = Synthetic.Index(CatPool.Cards());
        Assert.DoesNotContain(index.Meta.Archetypes, a => a.Id == "typal-aura");
        // Food is on one creature and two artifacts: it is a token kind, not a tribe.
        Assert.DoesNotContain(index.Meta.Archetypes, a => a.Id == "typal-food");
    }

    [Fact]
    public void MechanicsCollectMembersFromTagsAndKeywords()
    {
        var cards = CatPool.Cards().Append(
            Synthetic.Card("Ajani's Pridemate", "{1}{W}", "Creature — Cat Soldier", "Whenever you gain life, put a +1/+1 counter on Ajani's Pridemate.", power: 2, toughness: 2)).ToArray();
        var index = Synthetic.Index(cards);
        var (member, payoff) = Tags(index, "lifegain");
        Assert.True(C(index, "Gingerbread Cat").HasTag(member));
        Assert.True(C(index, "Ajani's Pridemate").HasTag(payoff));
        var rule = index.GetRule(C(index, "Ajani's Pridemate").GetTag(payoff)!.Value.RuleId);
        Assert.Equal("theme-tag", rule!.Key);
    }

    [Fact]
    public void BuildsATribeDeckAndSaysWhatItIsBuiltFrom()
    {
        var index = Synthetic.Index(CatPool.Cards());
        var engine = new DeckEngine(index);
        var result = engine.AnalyzeAll(Synthetic.Collection(index, CatPool.Owned()), null);
        var deck = result.Built["typal-cat-W"];
        Assert.Equal(60, deck.TotalCards);
        Assert.Contains(deck.Spells, e => e.Card.Name == "Regal Caracal");
        Assert.DoesNotContain(deck.Spells, e => e.Card.Name == "Picnic Basket");
        Assert.Matches(@"^\d+ Cats · \d+ payoffs", Texts.DeckSummary(deck, index, Language.En));
        Assert.Matches(@"^Cats: \d+ · nagrody: \d+", Texts.DeckSummary(deck, index, Language.Pl));
    }

    [Fact]
    public void ATribeWithoutPayoffsIsNoDeck()
    {
        // Twelve Cats and nothing that rewards Cats: no synergy, however many Cats.
        var more = Enumerable.Range(1, 12).Select(i => Synthetic.Card($"Cat Number {i}", "{W}", "Creature — Cat", power: 1, toughness: 1)).ToArray();
        var index = Synthetic.Index(CatPool.Cards().Concat(more).ToArray());
        var engine = new DeckEngine(index);
        var result = engine.Score(engine.Units.First(u => u.Id == "typal-cat-W"), Synthetic.Collection(index, more.Select(c => (c.Name, 4)).ToArray()), null);
        Assert.False(result.PassesGate);
        Assert.Contains(result.Failures, f => f.Selector.Tag == "theme:typal-cat:payoff");
    }

    [Fact]
    public void DropsADeckThatRepeatsAStrongerDeckOfAnotherTheme()
    {
        // Every Knight here is also a Cat, and ten cards fill both decks: the Knights deck would be the Cats deck again.
        var knights = Enumerable.Range(1, 6).Select(i => Synthetic.Card($"Cat Knight {i}", "{1}{W}", "Creature — Cat Knight", power: 2, toughness: 2)).ToArray();
        var lord = Synthetic.Card("Knight Captain", "{2}{W}", "Creature — Human Knight", "Other Knights you control get +1/+1.", power: 2, toughness: 2);
        var marshal = Synthetic.Card("Knight Marshal", "{3}{W}", "Creature — Human Knight", "Whenever another Knight you control enters, draw a card.", power: 3, toughness: 3);
        var index = Synthetic.Index(CatPool.Cards().Concat(knights).Append(lord).Append(marshal).ToArray());
        var engine = new DeckEngine(index);
        var owned = knights.Select(k => (k.Name, 4)).Concat([("Leonin Skyhunter", 4), ("Regal Caracal", 4), ("Arahbo, Roar of the World", 4), (lord.Name, 4), (marshal.Name, 1), ("Plains", 30)]).ToArray();
        var result = engine.AnalyzeAll(Synthetic.Collection(index, owned), null);

        var pair = result.Duplicates.Where(d => d.Key.StartsWith("typal-", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(pair);
        Assert.All(pair, d => Assert.DoesNotContain(result.Ranked, r => r.Unit.Id == d.Key));
        Assert.All(pair, d => Assert.True(DeckEngine.Overlap(result.Built[d.Value], engine.Build(engine.Score(engine.Units.First(u => u.Id == d.Key), Synthetic.Collection(index, owned), null), null)) >= index.Meta.Settings.Assembly.DuplicateOverlap));
    }

    [Fact]
    public void ListsTheThemesTheCollectionAlmostSupports()
    {
        var index = Synthetic.Index(CatPool.Cards());
        var engine = new DeckEngine(index);
        // Two Cats that reward Cats: the tribe is within reach but not buildable.
        var collection = Synthetic.Collection(index, ("Regal Caracal", 2), ("Arahbo, Roar of the World", 1), ("Catapult Captain", 4), ("Plains", 30));
        var result = engine.AnalyzeAll(collection, null);
        var miss = Assert.Single(result.Ranked, r => r.Unit.Archetype.Id == "typal-cat");
        Assert.False(miss.PassesGate);
        Assert.Contains("Cat", Texts.GateFailure(miss.Failures[0], index, Language.En));
        Assert.True(result.Ranked.Count(r => !r.PassesGate) <= index.Meta.Settings.Assembly.NearMisses);
    }
}
