using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;
using DeckBuilder.DataBuild.Build;

namespace DeckBuilder.Core.Tests;

public class MatcherTests
{
    private static CardIndex BuildIndex() => Synthetic.Index(
        Synthetic.Card("Lightning Bolt", "{R}", "Instant", "Lightning Bolt deals 3 damage to any target.", rank: 10, set: "m10", number: "146"),
        Synthetic.Card("Lightning Bold", "{R}", "Instant", "Nothing.", rank: 5000),
        Synthetic.Card("Fire // Ice", "{1}{R}", "Instant // Instant", "", identity: "RU",
            faces: [new FaceData { Name = "Fire", ManaCost = "{1}{R}", TypeLine = "Instant", OracleText = "Fire deals 2 damage divided as you choose among one or two targets.", Power = -1, Toughness = -1, Colors = Core.Model.Color.R },
                    new FaceData { Name = "Ice", ManaCost = "{1}{U}", TypeLine = "Instant", OracleText = "Tap target permanent.\nDraw a card.", Power = -1, Toughness = -1, Colors = Core.Model.Color.U }],
            layout: Core.Model.Layout.Split),
        Synthetic.Card("Counterspell", "{U}{U}", "Instant", "Counter target spell.", rank: 20));

    [Fact]
    public void MatchesExactNamesCaseInsensitively()
    {
        var index = BuildIndex();
        var collection = Synthetic.Collection(index, ("lightning bolt", 4), ("COUNTERSPELL", 2));
        Assert.Equal(2, collection.Cards.Count);
        Assert.Equal(6, collection.TotalCopies);
        Assert.Equal(2, collection.Report.ByMethod[MatchMethod.ExactName]);
    }

    [Fact]
    public void MergesQuantitiesAcrossRows()
    {
        var index = BuildIndex();
        var collection = Synthetic.Collection(index, ("Lightning Bolt", 2), ("Lightning Bolt", 3));
        var owned = Assert.Single(collection.Cards);
        Assert.Equal(5, owned.Quantity);
        Assert.Equal(2, owned.Printings.Count);
    }

    [Fact]
    public void MatchesASingleFaceName()
    {
        var index = BuildIndex();
        var collection = Synthetic.Collection(index, ("Fire", 1), ("Fire / Ice", 1));
        Assert.Single(collection.Cards);
        Assert.Equal("Fire // Ice", collection.Cards[0].Card.Name);
        Assert.Equal(1, collection.Report.ByMethod[MatchMethod.FaceName]);
        Assert.Equal(1, collection.Report.ByMethod[MatchMethod.ExactName]);
    }

    [Fact]
    public void FuzzyMatchesTyposButNotAmbiguousOnes()
    {
        var index = BuildIndex();
        var collection = Synthetic.Collection(index, ("Counterspel", 1), ("Lightning Bolx", 1));
        Assert.Single(collection.Cards);
        Assert.Equal("Counterspell", collection.Cards[0].Card.Name);
        Assert.Single(collection.Report.Fuzzy);
        // "Lightning Bolx" is one edit from both Bolt and Bold: ambiguous, so it stays unmatched with a suggestion.
        var unmatched = Assert.Single(collection.Report.Unmatched);
        Assert.Equal("Lightning Bolx", unmatched.Name);
        Assert.NotNull(unmatched.Suggestion);
    }

    [Fact]
    public void ExcludesZeroQuantityAndUnknownCards()
    {
        var index = BuildIndex();
        var rows = new List<CollectionRow>
        {
            new(2, "Counterspell", 0, null, null, null, Finish.Unknown, null),
            new(3, "Totally Made Up Card", 1, null, null, null, Finish.Unknown, null),
        };
        var collection = new CollectionMatcher(index).Match(rows);
        Assert.Empty(collection.Cards);
        Assert.Single(collection.Report.Excluded);
        Assert.Single(collection.Report.Unmatched);
    }

    [Fact]
    public void MatchesRowsNamingAPrintingByName()
    {
        var index = BuildIndex();
        var rows = new List<CollectionRow>
        {
            new(2, "Lightning Bolt", 1, "m10", "146", null, Finish.Foil, null),
            new(3, "Counterspell", 2, null, null, "b0c2e8f0-8e0e-4b2f-9d2c-000000000001", Finish.Unknown, null),
            // A set and number of another card do not override the name.
            new(4, "Counterspell", 1, "m10", "146", null, Finish.Unknown, null),
        };
        var collection = new CollectionMatcher(index, new HashSet<string> { "m10" }).Match(rows);
        Assert.Equal(3, collection.Report.ByMethod[MatchMethod.ExactName]);
        Assert.Equal(2, collection.Cards.Count);
        Assert.Equal(3, collection.Cards.Single(c => c.Card.Name == "Counterspell").Quantity);
        var bolt = Assert.Single(collection.Cards.Single(c => c.Card.Name == "Lightning Bolt").Printings);
        Assert.Equal(("m10", "146", Finish.Foil), (bolt.SetCode, bolt.CollectorNumber, bolt.Finish));
    }

    [Fact]
    public void TreatsUnknownTokenSetsAsTokens()
    {
        var index = BuildIndex();
        var rows = new List<CollectionRow>
        {
            new(2, "Counterspell", 1, "tm10", "5", null, Finish.Unknown, null),
            // A set of the index is never a token set, whatever its code.
            new(3, "Counterspell", 1, "tsr1", "5", null, Finish.Unknown, null),
        };
        var collection = new CollectionMatcher(index, new HashSet<string> { "m10", "tsr1" }).Match(rows);
        var owned = Assert.Single(collection.Cards);
        Assert.Equal(3, owned.Printings[0].Line);
        var excluded = Assert.Single(collection.Report.Excluded);
        Assert.Equal((2, "token"), (excluded.Line, excluded.Reason));
    }

    [Fact]
    public void MatchesArenaIdsThroughTheArenaMapAndReportsUnknownOnes()
    {
        var index = BuildIndex();
        var bolt = index.FindByName("lightning bolt")[0];
        var arenaIds = ArenaIdMap.FromPairs([(70001, bolt.Id)]);
        var rows = new List<CollectionRow>
        {
            new(1, "", 4, null, null, null, Finish.Unknown, null, 70001),
            new(2, "", 1, null, null, null, Finish.Unknown, null, 99999),
        };
        var collection = new CollectionMatcher(index, null, arenaIds).Match(rows);
        var owned = Assert.Single(collection.Cards);
        Assert.Equal("Lightning Bolt", owned.Card.Name);
        Assert.Equal(MatchMethod.ArenaId, owned.Printings[0].Method);
        Assert.Equal(1, collection.Report.ByMethod[MatchMethod.ArenaId]);
        var unmatched = Assert.Single(collection.Report.Unmatched);
        Assert.Equal("Arena #99999", unmatched.Name);
        Assert.Null(unmatched.Suggestion);
    }

    [Fact]
    public void ArenaCardsFallBackToArenasExactNameAndAreNeverGuessed()
    {
        var rows = new List<CollectionRow>
        {
            // A printing the index has no Arena id for.
            new(1, "Lightning Bolt", 2, null, null, null, Finish.Unknown, null, 88888),
            // One letter off an index card: a different, digital-only card rather than a typo.
            new(2, "Lightning Bolts", 1, null, null, null, Finish.Unknown, null, 88889),
            new(3, "", 1, null, null, null, Finish.Unknown, null, 88890),
        };
        var collection = new CollectionMatcher(BuildIndex()).Match(rows);

        var owned = Assert.Single(collection.Cards);
        Assert.Equal(("Lightning Bolt", 2), (owned.Card.Name, owned.Quantity));
        Assert.Equal(MatchMethod.ExactName, owned.Printings[0].Method);
        Assert.Empty(collection.Report.Fuzzy);
        Assert.Equal([("Lightning Bolts", (string?)null), ("Arena #88890", null)], collection.Report.Unmatched.Select(u => (u.Name, u.Suggestion)));
    }
}
