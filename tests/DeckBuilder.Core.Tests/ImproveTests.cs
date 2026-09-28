using DeckBuilder.Core.Assembly;
using DeckBuilder.Core.Improve;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Model;
using DeckBuilder.Core.Workflow;
using DeckBuilder.DataBuild.Build;

namespace DeckBuilder.Core.Tests;

public class DeckListTests
{
    [Fact]
    public void TheBuiltListEvaluatesToTheSameDeck()
    {
        var index = Synthetic.Index(CatPool.Cards());
        var engine = new DeckEngine(index);
        var collection = Synthetic.Collection(index, CatPool.Owned());
        var unit = engine.Units.First(u => u.Id == "typal-cat-W");
        var built = engine.Build(engine.Score(unit, collection, null), null);

        var deck = engine.Evaluate(unit, DeckImprover.ListOf(built), collection, null);
        Assert.Equal(built.Synergy, deck.Synergy);
        Assert.Equal(built.LinksPerCard, deck.LinksPerCard);
        Assert.Equal(60, deck.TotalCards);
        Assert.Equal(built.Curve, deck.Curve);
        Assert.Equal(built.Sources, deck.Sources);
        Assert.Equal(built.QuotaStatus.Select(q => q.Have), deck.QuotaStatus.Select(q => q.Have));
        Assert.Equal(built.Spells.Select(e => (e.Card.Name, e.Copies)), deck.Spells.Select(e => (e.Card.Name, e.Copies)));
        Assert.All(deck.Spells, e => Assert.NotNull(e.Owned));
        Assert.DoesNotContain(deck.Warnings, w => w.Kind is WarningKind.WrongSize or WarningKind.NotLegal or WarningKind.OffColor or WarningKind.TooManyCopies);
    }

    [Fact]
    public void AListMayBreakTheRulesAndSaysHow()
    {
        var jetmir = Synthetic.Card("Jetmir, Nexus of Revels", "{1}{R}{G}{W}", "Legendary Creature — Cat Demon", "Creatures you control get +1/+0 and have vigilance.", power: 5, toughness: 4);
        var index = Synthetic.Index(CatPool.Cards().Append(jetmir).ToArray());
        var engine = new DeckEngine(index);
        var collection = Synthetic.Collection(index, CatPool.Owned());
        Card C(string name) => index.FindByName(Matching.NameKey.Normalize(name))[0];

        var deck = engine.Evaluate(engine.Units.First(u => u.Id == "typal-cat-W"),
            [(C("Savannah Lions"), 5), (C("Jetmir, Nexus of Revels"), 1), (C("Plains"), 20)], collection, null);
        Assert.Contains(deck.Warnings, w => w.Kind == WarningKind.TooManyCopies && w.Label == "Savannah Lions" && w.Value == 5);
        Assert.Contains(deck.Warnings, w => w.Kind == WarningKind.OffColor && w.Label == "Jetmir, Nexus of Revels");
        Assert.Contains(deck.Warnings, w => w.Kind == WarningKind.WrongSize && w.Value == 26);
        // Not owned: no owned copies to point at, so the page lists it to craft.
        Assert.Null(deck.Spells.Single(e => e.Card.Name == "Jetmir, Nexus of Revels").Owned);
        Assert.Equal(20, deck.Basics[Color.W]);
    }
}

public class DeckImproverTests
{
    /// <summary>A Cat that rewards Cats, on Arena as a rare, that the player does not own.</summary>
    private static ProcessedCard Sovereign() => Synthetic.Card("Pride Sovereign", "{2}{W}", "Creature — Cat Warrior", "Pride Sovereign gets +1/+1 for each other Cat you control.", power: 2, toughness: 2);

    private static (CardIndex Index, DeckEngine Engine, Matching.Collection Collection, Deck Deck) Cats(Action<ProcessedCard[]>? arena = null, params ProcessedCard[] extra)
    {
        var cards = CatPool.Cards().Concat(extra).ToArray();
        arena?.Invoke(cards);
        var index = Synthetic.Index(cards);
        var engine = new DeckEngine(index);
        var collection = Synthetic.Collection(index, CatPool.Owned());
        var deck = engine.Build(engine.Score(engine.Units.First(u => u.Id == "typal-cat-W"), collection, null), null);
        return (index, engine, collection, deck);
    }

    /// <summary>Every card on Arena as a common, the given ones at their rarity.</summary>
    private static Action<ProcessedCard[]> OnArena(params (string Name, Rarity Rarity)[] rarities) => cards =>
    {
        foreach (var c in cards) c.ArenaRarity = (int)Rarity.Common;
        foreach (var (name, rarity) in rarities) cards.Single(c => c.Name == name).ArenaRarity = (int)rarity;
    };

    [Fact]
    public void SuggestsCardsToCraftWithinTheWildcardBudget()
    {
        var (index, _, collection, deck) = Cats(OnArena(("Pride Sovereign", Rarity.Rare)), Sovereign());
        var improver = new DeckImprover(index, index.Meta.Settings);

        // Owned only: the Sovereign costs wildcards.
        var owned = improver.Suggest(deck, collection, null, new ImproveOptions());
        Assert.DoesNotContain(owned.Menu, a => a.Card.Name == "Pride Sovereign");
        Assert.All(owned.Menu, a => Assert.Equal(0, a.Craft));

        var two = improver.Suggest(deck, collection, null, new ImproveOptions { Budget = new WildcardBudget(0, 0, 2, 0) });
        var sovereign = Assert.Single(two.Menu, a => a.Card.Name == "Pride Sovereign");
        Assert.Equal((2, 2, Rarity.Rare), (sovereign.Copies, sovereign.Craft, sovereign.CraftRarity));
        Assert.True(sovereign.SynergyGain > 0);
        Assert.Contains(sovereign.LinkThemes, l => index.Themes[l.Theme].Id == "typal-cat");
        Assert.Equal(2, sovereign.Cuts.Sum(c => c.Copies));
        Assert.Contains(two.Plan, a => a.Id == sovereign.Id);

        // The change limit caps the copies too.
        var three = improver.Suggest(deck, collection, null, new ImproveOptions { Budget = new WildcardBudget(0, 0, 4, 0), MaxChanges = 3 });
        Assert.Equal(3, three.Menu.Single(a => a.Card.Name == "Pride Sovereign").Copies);
        Assert.True(three.Plan.Sum(a => a.Copies) <= 3);
    }

    [Fact]
    public void CardsNotOnArenaAreNeverCrafted()
    {
        // The index knows Arena: every card is on it but the Sovereign.
        var (index, _, collection, deck) = Cats(cards =>
        {
            foreach (var c in cards) c.ArenaRarity = (int)Rarity.Common;
            cards.Single(c => c.Name == "Pride Sovereign").ArenaRarity = -1;
        }, Sovereign());
        Assert.True(index.HasArena);
        var menu = new DeckImprover(index, index.Meta.Settings).Suggest(deck, collection, null, new ImproveOptions { Budget = new WildcardBudget(9, 9, 9, 9) }).Menu;
        Assert.DoesNotContain(menu, a => a.Card.Name == "Pride Sovereign");
    }

    [Fact]
    public void CutsTakeTheCardsWorkingWithTheFewestAndSpareKeptOnes()
    {
        var (index, engine, collection, deck) = Cats(OnArena(("Pride Sovereign", Rarity.Rare)), Sovereign());
        var improver = new DeckImprover(index, index.Meta.Settings);
        var sovereign = index.FindByName(Matching.NameKey.Normalize("Pride Sovereign"))[0];

        var resolution = improver.Resolve(deck, collection, null, [(sovereign, 4)], []);
        Assert.Equal(4, resolution.Cuts.Sum(c => c.Copies));
        var after = engine.Evaluate(deck.Unit, resolution.List, collection, null);
        Assert.Equal(60, after.TotalCards);
        Assert.Equal(4, after.Spells.Single(e => e.Card.Name == "Pride Sovereign").Copies);
        Assert.True(after.Synergy > deck.Synergy);
        // The deck's minimums met before are met after.
        foreach (var (quota, have) in deck.QuotaStatus.Where(q => q.Have >= q.Quota.Min))
            Assert.True(after.QuotaStatus.Single(q => q.Quota == quota).Have >= quota.Min, quota.Key);

        // The cut cards work with no more of the deck than any card that stayed, unless that card counts toward a minimum the deck
        // does not exceed (removal, members of the theme).
        var linksBefore = deck.Spells.ToDictionary(e => e.Card.Name, e => e.Links.Sum(l => l.Count));
        var firstCut = resolution.Cuts.OrderBy(c => linksBefore[c.Card.Name]).First().Card;
        var tight = deck.QuotaStatus.Where(q => q.Have <= q.Quota.Min).Select(q => q.Quota).ToList();
        bool Needed(Card card) => tight.Any(q => DeckAssembler.MatchesCandidate(q.Match, Feasibility.CandidatePool.Describe(deck.Unit, new Matching.OwnedCard(card), 4)));
        var spare = deck.Spells.Where(e => e.Card.Name != "Pride Sovereign" && !Needed(e.Card)).Min(e => linksBefore[e.Card.Name]);
        Assert.Equal(spare, linksBefore[firstCut.Name]);

        // Kept: never cut.
        var kept = improver.Resolve(deck, collection, null, [(sovereign, 4)], [firstCut]);
        Assert.DoesNotContain(kept.Cuts, c => c.Card.Id == firstCut.Id);
        Assert.Equal(4, kept.Cuts.Sum(c => c.Copies));
    }

    [Fact]
    public void ANewCardTakesThePlaceOfTheCardItEmptied()
    {
        var (index, _, collection, deck) = Cats(OnArena(("Pride Sovereign", Rarity.Rare)), Sovereign());
        var improver = new DeckImprover(index, index.Meta.Settings);
        var sovereign = index.FindByName(Matching.NameKey.Normalize("Pride Sovereign"))[0];
        var list = DeckImprover.ListOf(deck);
        var resolution = improver.Resolve(deck, collection, null, [(sovereign, 4)], []);

        var emptied = list.Where(x => resolution.List.All(y => y.Card.Id != x.Card.Id)).Select(x => x.Card).ToList();
        if (emptied.Count > 0)
            Assert.Equal(list.FindIndex(x => x.Card.Id == emptied[0].Id), resolution.List.FindIndex(x => x.Card.Id == sovereign.Id));
        Assert.Equal(60, resolution.List.Sum(x => x.Copies));
    }

    [Fact]
    public void SelectMakesTheChosenAdditionsFitTogether()
    {
        var engineOnly = Synthetic.Card("Leonin Warleader", "{2}{W}{W}", "Creature — Cat Soldier", "Whenever Leonin Warleader attacks, create two 1/1 white Cat creature tokens with lifelink that are tapped and attacking.", power: 4, toughness: 4);
        var (index, _, collection, deck) = Cats(OnArena(("Pride Sovereign", Rarity.Rare), ("Leonin Warleader", Rarity.Rare)), Sovereign(), engineOnly);
        var improver = new DeckImprover(index, index.Meta.Settings);
        var options = new ImproveOptions { Budget = new WildcardBudget(0, 0, 5, 0), MaxChanges = 8 };
        var menu = improver.Suggest(deck, collection, null, options).Menu;
        var ordered = menu.Where(a => a.Card.Name is "Leonin Warleader" or "Pride Sovereign").OrderBy(a => a.Card.Name).ToList();
        Assert.Equal(2, ordered.Count);

        // Five rare wildcards: the first gets four, the second what is left.
        var chosen = improver.Select(deck, collection, null, ordered, [], options);
        Assert.Equal(2, chosen.Count);
        Assert.Equal(5, chosen.Sum(a => a.Craft));
        Assert.Equal(4, chosen[0].Copies);
        Assert.Equal(1, chosen[1].Copies);
    }

    [Fact]
    public void EachAdditionIsSizedOnItsOwnForTheDeckAsItIs()
    {
        var engineOnly = Synthetic.Card("Leonin Warleader", "{2}{W}{W}", "Creature — Cat Soldier", "Whenever Leonin Warleader attacks, create two 1/1 white Cat creature tokens with lifelink that are tapped and attacking.", power: 4, toughness: 4);
        var (index, engine, collection, deck) = Cats(OnArena(("Pride Sovereign", Rarity.Rare), ("Leonin Warleader", Rarity.Rare)), Sovereign(), engineOnly);
        var improver = new DeckImprover(index, index.Meta.Settings);
        var options = new ImproveOptions { Budget = new WildcardBudget(0, 0, 5, 0), MaxChanges = 60 };
        Addition Asked(string name, int copies) => new("x", SwapKind.Synergy, index.Cards.Single(c => c.Name == name), copies, 0, Rarity.Common, 0, 0, 0, false);

        // Five rare wildcards: each gets its four copies, as neither is made before the other.
        var each = improver.Each(deck, collection, null, [Asked("Pride Sovereign", 4), Asked("Leonin Warleader", 4)], [], options);
        Assert.Equal([4, 4], each.Select(a => a!.Copies));
        Assert.All(each, a => Assert.Equal(4, a!.Cuts.Sum(c => c.Copies)));
        // What Resolve then does with one of them is what it said it would cut.
        var made = improver.Resolve(deck, collection, null, [(each[0]!.Card, 4)], []);
        Assert.Equal(each[0]!.Cuts.Select(c => (c.Card.Name, c.Copies)).OrderBy(c => c.Name), made.Cuts.Select(c => (c.Card.Name, c.Copies)).OrderBy(c => c.Name));

        // Sized again for the deck after that change: the Sovereign has no room left, and one rare wildcard left buys one Warleader.
        var after = engine.Evaluate(deck.Unit, made.List, collection, null);
        var again = improver.Each(after, collection, null, [Asked("Pride Sovereign", 4), Asked("Leonin Warleader", 4)], [], new ImproveOptions { Budget = new WildcardBudget(0, 0, 1, 0), MaxChanges = 60 });
        Assert.Null(again[0]);
        Assert.Equal(1, again[1]!.Copies);
    }

    [Fact]
    public void ManaAdditionsAreDualLandsInPlaceOfBasics()
    {
        var dual = Synthetic.Card("Caves of Koilos", "", "Land", "{T}: Add {C}.\n{T}: Add {W} or {B}. Caves of Koilos deals 1 damage to you.", identity: "WB", produced: "WB");
        var filter = Synthetic.Card("Hidden Grotto", "", "Land", "When Hidden Grotto enters, surveil 1.\n{T}: Add {C}.\n{1}, {T}: Add one mana of any color.", identity: "C", produced: "WUBRG");
        var cards = AristocratsPool.Cards().Concat([dual, filter]).ToArray();
        var texts = cards.ToDictionary(c => c.Name, c => c.Faces[0].OracleText);
        var index = Synthetic.Index(cards);
        var engine = new DeckEngine(index);
        var collection = Synthetic.Collection(index, AristocratsPool.Owned());
        var deck = engine.Build(engine.Score(engine.Units.First(u => u.Id == "sacrifice-WB"), collection, null), null);

        var menu = new DeckImprover(index, index.Meta.Settings).Suggest(deck, collection, null, new ImproveOptions
        {
            Budget = new WildcardBudget(8, 0, 0, 0),
            Text = card => texts.GetValueOrDefault(card.Name, ""),
        }).Menu;
        var mana = menu.Where(a => a.Kind == SwapKind.Mana).ToList();
        // Only lands that name the deck's colors in a free ability: the dual, not the land filtering any color for {1}.
        Assert.DoesNotContain(mana, a => a.Card.Name == "Hidden Grotto");
        var caves = Assert.Single(mana, a => a.Card.Name == "Caves of Koilos");
        Assert.False(caves.Tapped);
        Assert.All(caves.Cuts, c => Assert.True(c.Card.IsBasicLand));
        Assert.Equal(caves.Copies, caves.Cuts.Sum(c => c.Copies));
        Assert.Equal(caves.Copies, caves.SourceGain);
    }

    [Fact]
    public void NamedColorsReadFreeManaAbilities()
    {
        Assert.Equal(Colors.Parse("WB"), ManaText.NamedColors("{T}: Add {C}.\n{T}: Add {W} or {B}. This land deals 1 damage to you."));
        Assert.Equal(Colors.Parse("RW"), ManaText.NamedColors("{T}: Add {W}.\n{T}: Add {R}. Activate only if you control a Mountain or a Plains."));
        Assert.Equal(Color.None, ManaText.NamedColors("{T}: Add {C}.\n{1}, {T}: Add one mana of any color."));
        Assert.Equal(Color.None, ManaText.NamedColors("{T}: Add {C}.\n{W}, {T}: Add {W}{W}."));
    }
}

public class CardTextTests
{
    [Fact]
    public void TheIndexCarriesRulesTextAndArenaRarity()
    {
        var face1 = new FaceData { Name = "Bonecrusher Giant", ManaCost = "{2}{R}", TypeLine = "Creature — Giant", OracleText = "Whenever Bonecrusher Giant becomes the target of a spell, it deals 2 damage to that spell's controller.", Power = 4, Toughness = 3, Colors = Color.R };
        var face2 = new FaceData { Name = "Stomp", ManaCost = "{1}{R}", TypeLine = "Instant — Adventure", OracleText = "Damage can't be prevented this turn. Stomp deals 2 damage to any target.", Power = -1, Toughness = -1, Colors = Color.R };
        var giant = Synthetic.Card("Bonecrusher Giant // Stomp", "{2}{R}", "Creature — Giant // Instant — Adventure", faces: [face1, face2], layout: Layout.Adventure);
        giant.ArenaRarity = (int)Rarity.Rare;
        var lions = Synthetic.Card("Savannah Lions", "{W}", "Creature — Cat", "", power: 2, toughness: 1);

        Assert.Equal("Bonecrusher Giant {2}{R} (Creature — Giant) 4/3: Whenever Bonecrusher Giant becomes the target of a spell, it deals 2 damage to that spell's controller.\n// Stomp {1}{R} (Instant — Adventure): Damage can't be prevented this turn. Stomp deals 2 damage to any target.", IndexWriter.TextOf(giant));

        var texts = IndexWriter.Texts([giant, lions]);
        using var stream = new MemoryStream(CardTexts.Gzip(texts.ToJson()));
        var read = CardTexts.ReadGzip(stream);
        Assert.Equal(IndexWriter.TextOf(giant), read.Get(0));
        Assert.Equal("", read.Get(1));
        Assert.Equal("", read.Get(99));

        var doc = IndexWriter.ToDocument([giant, lions]);
        Assert.Equal([(int)Rarity.Rare, -1], doc.ArenaRarity);
        var back = IndexBinary.Read(IndexBinary.Write(doc));
        Assert.Equal(doc.ArenaRarity, back.ArenaRarity);
    }
}

public class CustomDeckTests
{
    [Fact]
    public void CustomUnitIdsCarryTheColors()
    {
        Assert.Equal("custom-WB", CustomDecks.UnitId(Color.W | Color.B));
        Assert.True(CustomDecks.TryParseUnitId("custom-WB", out var colors));
        Assert.Equal(Color.W | Color.B, colors);
        Assert.True(CustomDecks.TryParseUnitId("custom-C", out var none));
        Assert.Equal(Color.None, none);
        Assert.False(CustomDecks.TryParseUnitId("custom-", out _));
        Assert.False(CustomDecks.TryParseUnitId("custom-XY", out _));
        Assert.False(CustomDecks.TryParseUnitId("typal-cat-W", out _));
    }

    [Fact]
    public void ADeckBuiltFromOneCardGetsItsLandsAndGrowsIntoEmptySlots()
    {
        var index = Synthetic.Index(CatPool.Cards());
        var engine = new DeckEngine(index);
        var collection = Synthetic.Collection(index, CatPool.Owned());
        Card C(string name) => index.FindByName(Matching.NameKey.Normalize(name))[0];
        var unit = CustomDecks.Unit(index, Color.W);

        var deck = engine.Complete(unit, [(C("Regal Caracal"), 4)], collection, null);
        Assert.Equal("custom-W", deck.Id);
        Assert.Equal(4, deck.SpellCopies);
        Assert.InRange(deck.LandCount, 22, 24);
        Assert.Equal(deck.LandCount, deck.Basics[Color.W]);
        Assert.Contains(deck.Warnings, w => w.Kind == WarningKind.WrongSize && w.Value == 4 + deck.LandCount);

        // Cats work with the Caracal; the deck has room, so nothing is cut for them.
        var improver = new DeckImprover(index, index.Meta.Settings);
        var options = new ImproveOptions { MaxChanges = 12, RequireGain = false };
        var improvement = improver.Suggest(deck, collection, null, options, [C("Regal Caracal")]);
        Assert.Contains(improvement.Menu, a => a.Card.Name == "Savannah Lions");
        Assert.All(improvement.Menu, a => Assert.Empty(a.Cuts));
        Assert.InRange(improvement.Plan.Sum(a => a.Copies), 1, 12);

        // A card with no links (Swift Justice) still comes in when the player or Claude chooses it.
        var chosen = improver.Select(deck, collection, null, [new Addition("n1", SwapKind.Synergy, C("Swift Justice"), 4, 0, Rarity.Common, 0, 0, 0, false)], [], options);
        Assert.Equal(4, Assert.Single(chosen).Copies);

        var grown = improver.Resolve(deck, collection, null, [(C("Savannah Lions"), 4), (C("Swift Justice"), 4)], []);
        Assert.Empty(grown.Cuts);
        var after = engine.Complete(unit, grown.List, collection, null);
        Assert.Equal(12, after.SpellCopies);
        Assert.True(after.Synergy > 0);
    }

    [Fact]
    public void TooManySpellsShrinkTheLandsToTheirMinimumAndSaySo()
    {
        var index = Synthetic.Index(CatPool.Cards());
        var engine = new DeckEngine(index);
        var collection = Synthetic.Collection(index, CatPool.Owned());
        Card C(string name) => index.FindByName(Matching.NameKey.Normalize(name))[0];

        // 36 spells: lands fill the rest to 60.
        var names = CatPool.Cards().Select(c => c.Name).Take(9).ToList();
        var fit = engine.Complete(CustomDecks.Unit(index, Color.W), names.Select(n => (C(n), 4)).ToList(), collection, null);
        Assert.Equal(36, fit.SpellCopies);
        Assert.Equal(60, fit.TotalCards);

        // 40 spells: the lands stop at the bottom of their range and the deck says it is over 60.
        names = CatPool.Cards().Select(c => c.Name).Take(10).ToList();
        var over = engine.Complete(CustomDecks.Unit(index, Color.W), names.Select(n => (C(n), 4)).ToList(), collection, null);
        Assert.Equal(over.Unit.Archetype.Lands.Min, over.LandCount);
        Assert.Contains(over.Warnings, w => w.Kind == WarningKind.WrongSize && w.Value == 40 + over.LandCount);
    }
}
