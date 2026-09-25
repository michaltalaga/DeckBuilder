using DeckBuilder.Core.Arena;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Index;

namespace DeckBuilder.Core.Tests;

public class ArenaCollectionTests
{
    [Fact]
    public void CompactJsonRoundTripsAndIsDetectedAsArena()
    {
        var json = ArenaCollection.ToJson(new Dictionary<int, int> { [75454] = 1, [66091] = 4 });
        Assert.Equal("{\"source\":\"mtga\",\"cards\":{\"66091\":4,\"75454\":1}}", json);

        var parsed = ProviderDetector.Parse(json);
        Assert.Equal(ArenaCollection.ProviderId, parsed.ProviderId);
        Assert.Null(parsed.Error);
        Assert.Equal([(66091, 4, ""), (75454, 1, "")], parsed.Rows.Select(r => (r.ArenaId, r.Quantity, r.Name)));
    }

    [Fact]
    public void NamesTravelWithTheJsonAndNameTheRows()
    {
        var json = ArenaCollection.ToJson(
            new Dictionary<int, int> { [102832] = 1, [75444] = 2 },
            new Dictionary<int, string> { [102832] = "Sylvan Library" });
        Assert.EndsWith(",\"names\":{\"102832\":\"Sylvan Library\"}}", json);

        Assert.True(ArenaCollection.TryRead(json, out var cards, out var names));
        var rows = ArenaCollection.ToParsed(cards, names).Rows;
        Assert.Equal([(75444, ""), (102832, "Sylvan Library")], rows.Select(r => (r.ArenaId, r.Name)));
    }

    [Fact]
    public void ReadsTheJsonOfTheEarlierLogImport()
    {
        const string json = "{\"source\":\"mtga-log\",\"snapshot\":false,\"decks\":1,\"deckNames\":[\"Burn\"],\"cards\":{\"70001\":4}}";
        Assert.True(ArenaCollection.TryRead(json, out var cards, out _));
        Assert.Equal(4, cards[70001]);
    }

    [Fact]
    public void LeavesOtherTextToTheOtherFormats()
    {
        Assert.False(ArenaCollection.TryRead("{\"source\":\"elsewhere\",\"cards\":{\"1\":1}}", out _, out _));
        Assert.False(ArenaCollection.TryRead("{\"source\": broken", out _, out _));
        Assert.Equal("archidekt", ProviderDetector.Parse("Quantity,Name,Finish\n1,Doom Blade,Normal\n").ProviderId);
        Assert.Equal("text", ProviderDetector.Parse("4 Lightning Bolt").ProviderId);
    }

    [Fact]
    public void ReportsAnEmptyCollectionAndTextThatIsNotArenaJson()
    {
        Assert.Equal("arena-empty", ProviderDetector.Parse("{\"source\":\"mtga\",\"cards\":{}}").Error);
        Assert.Equal("unknown-format", ProviderDetector.Parse("4 Lightning Bolt", ArenaCollection.ProviderId).Error);
    }

    [Fact]
    public void ArenaIdMapRoundTripsThroughBytes()
    {
        var map = ArenaIdMap.FromPairs([(70002, 5), (70001, 3), (70001, 9)]);
        Assert.Equal(2, map.Count);
        var parsed = ArenaIdMap.Parse(map.ToBytes());
        Assert.True(parsed.TryResolve(70001, out var card));
        Assert.Equal(3, card);
        Assert.True(parsed.TryResolve(70002, out card));
        Assert.Equal(5, card);
        Assert.False(parsed.TryResolve(1, out _));
        Assert.Throws<ArgumentException>(() => ArenaIdMap.Parse(new byte[3]));
    }
}
