using DeckBuilder.Core.Arena;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Index;

namespace DeckBuilder.Core.Tests;

public class ArenaLogTests
{
    private const string Uuid = "0f1e2d3c-4b5a-6978-8a9b-0c1d2e3f4a5b";
    private const string NetUuid = "11111111-1111-1111-1111-111111111111";

    [Fact]
    public void ReadsTheLegacyCollectionDumpSpreadOverLines()
    {
        var log = string.Join("\n",
            "[UnityCrossThreadLogger]==> PlayerInventory.GetPlayerCardsV3 {\"id\":12}",
            "[UnityCrossThreadLogger]<== PlayerInventory.GetPlayerCardsV3(12)",
            "{",
            "  \"66091\": 4,",
            "  \"67890\": 1",
            "}",
            "[UnityCrossThreadLogger]<== PlayerInventory.GetPlayerInventory(13)",
            "{ \"wcCommon\": 3 }");
        var arena = ArenaLogParser.ParseText(log);
        Assert.True(arena.HasSnapshot);
        Assert.Equal(2, arena.SnapshotCards);
        Assert.Equal(4, arena.Cards[66091]);
        Assert.Equal(1, arena.Cards[67890]);
        Assert.Equal(0, arena.Decks);
        Assert.True(arena.ToParsed().Arena!.Snapshot);
    }

    [Fact]
    public void ReadsTheLegacyDumpWithPayloadWrappers()
    {
        var sameLine = "[UnityCrossThreadLogger]<== PlayerInventory.GetPlayerCardsV3 {\"id\":6,\"payload\":{\"66091\":2}}";
        Assert.Equal(2, ArenaLogParser.ParseText(sameLine).Cards[66091]);
        var stringPayload = "<== PlayerInventory.GetPlayerCardsV3 {\"id\":6,\"payload\":\"{\\\"66091\\\":3}\"}";
        Assert.Equal(3, ArenaLogParser.ParseText(stringPayload).Cards[66091]);
    }

    [Fact]
    public void ReadsOwnDecksFromTheStartUpCacheAndSkipsNetDecksAndPrecons()
    {
        var start = "{ \"InventoryInfo\": { \"Gems\": 20 }, \"DeckSummaries\": [ " +
                    "{ \"DeckIdInternal\": \"" + Uuid + "\", \"Name\": \"Merfolk Teeny\" }, " +
                    "{ \"DeckIdInternal\": \"" + NetUuid + "\", \"Name\": \"Borrowed\", \"NetDeckFolderIdInternal\": \"x\", \"IsNetDeck\": true } ], " +
                    "\"DecksInternal\": { \"" + Uuid + "\": { \"MainDeck\": [ { \"cardId\": 100, \"quantity\": 4 }, { \"cardId\": 101, \"quantity\": 2 } ], \"Sideboard\": [ { \"cardId\": 100, \"quantity\": 1 } ], \"CommandZone\": [], \"Companions\": [] }, " +
                    "\"" + NetUuid + "\": { \"MainDeck\": [ { \"cardId\": 200, \"quantity\": 4 } ] } } }";
        var precons = "<== DeckGetAllPreconDecksV3(" + Uuid + ")\n{\"CacheVersion\":1,\"PreconDecks\":[{\"Summary\":{\"Name\":\"?=?Loc/Decks/Precon/X\"},\"Deck\":{\"MainDeck\":[{\"cardId\":300,\"quantity\":4}]}}]}";
        var log = "<== StartHook(" + Uuid + ")\n" + start + "\n" + precons + "\n";
        var arena = ArenaLogParser.ParseText(log);
        Assert.False(arena.HasSnapshot);
        Assert.Equal(1, arena.Decks);
        Assert.Equal(new[] { "Merfolk Teeny" }, arena.DeckNames);
        Assert.Equal(5, arena.Cards[100]); // main deck + sideboard of the same deck
        Assert.Equal(2, arena.Cards[101]);
        Assert.False(arena.Cards.ContainsKey(200));
        Assert.False(arena.Cards.ContainsKey(300));
    }

    [Fact]
    public void ReadsDeckSavesEventDecksAndCoursesTakingTheMaximumPerCard()
    {
        var upsert = "[UnityCrossThreadLogger]==> DeckUpsertDeckV3 {\"id\":\"" + Uuid + "\",\"request\":\"{\\\"Summary\\\":{\\\"DeckId\\\":\\\"" + Uuid + "\\\",\\\"Name\\\":\\\"Vampiric Hunger\\\",\\\"IsNetDeck\\\":false},\\\"Deck\\\":{\\\"MainDeck\\\":[{\\\"cardId\\\":100,\\\"quantity\\\":3},{\\\"cardId\\\":102,\\\"quantity\\\":1}],\\\"Sideboard\\\":[]}}\"}";
        var borrowed = "[UnityCrossThreadLogger]==> EventSetDeckV3 {\"id\":\"x\",\"request\":\"{\\\"EventName\\\":\\\"Ladder\\\",\\\"Summary\\\":{\\\"Name\\\":\\\"Borrowed\\\",\\\"IsNetDeck\\\":true},\\\"Deck\\\":{\\\"MainDeck\\\":[{\\\"cardId\\\":400,\\\"quantity\\\":4}]}}\"}";
        var courses = "<== EventGetCoursesV2(" + Uuid + ")\n{\"Courses\":[{\"CourseId\":\"c1\",\"InternalEventName\":\"Ladder\",\"CourseDeckSummary\":{\"DeckId\":\"22222222-2222-2222-2222-222222222222\",\"Name\":\"Cold-Blooded Killers\"},\"CourseDeck\":{\"MainDeck\":[{\"cardId\":100,\"quantity\":4}],\"Sideboard\":[]},\"CardPool\":[500,500,501]}]}";
        // The course list is logged again and again; decks and pools are counted once per id.
        var arena = ArenaLogParser.ParseText(upsert + "\n" + borrowed + "\n" + courses + "\n" + courses + "\n");
        Assert.Equal(2, arena.Decks);
        Assert.Equal(1, arena.CardPools);
        Assert.Equal(4, arena.Cards[100]); // the most copies used in one deck
        Assert.Equal(1, arena.Cards[102]);
        Assert.Equal(2, arena.Cards[500]);
        Assert.Equal(1, arena.Cards[501]);
        Assert.False(arena.Cards.ContainsKey(400));
        Assert.Equal(new[] { "Vampiric Hunger", "Cold-Blooded Killers" }, arena.DeckNames);
    }

    [Fact]
    public void IgnoresGameStateAndNoise()
    {
        var log = string.Join("\n",
            "Initialize engine version: 2022.3.42f1",
            "[UnityCrossThreadLogger]15.09.2026 11:01:50",
            "{ \"transactionId\": \"x\", \"greToClientEvent\": { \"greToClientMessages\": [ { \"gameObjects\": [ { \"instanceId\": 1, \"grpId\": 75452, \"type\": \"GameObjectType_Card\" } ] } ] } }",
            "[UnityCrossThreadLogger][GreInterface Notices] {\"Warning\":[{\"message\":\"MainDeck is mentioned but this is not a deck\"}]}",
            "");
        var arena = ArenaLogParser.ParseText(log);
        Assert.Empty(arena.Cards);
        Assert.Equal("arena-empty", arena.ToParsed().Error);
    }

    [Fact]
    public void CompactJsonRoundTripsAndPlainDictsImportAsSnapshots()
    {
        var arena = new ArenaCollection();
        arena.AddDeck(new Dictionary<int, int> { [100] = 4 }, "d1", "Merfolk Teeny");
        arena.AddCardPool(new Dictionary<int, int> { [500] = 2 });
        var json = arena.ToJson();
        Assert.True(ArenaLogParser.LooksLikeArenaLog(json));
        var restored = ArenaLogParser.ParseText(json);
        Assert.Equal(2, restored.Cards.Count);
        Assert.Equal(4, restored.Cards[100]);
        Assert.Equal(2, restored.Cards[500]);
        Assert.Equal(1, restored.Decks);
        Assert.Equal(1, restored.CardPools);
        Assert.False(restored.HasSnapshot);
        Assert.Equal(new[] { "Merfolk Teeny" }, restored.DeckNames);

        var plain = ProviderDetector.Parse("{\"66091\": 4, \"67890\": 1}");
        Assert.Equal(ArenaCollection.ProviderId, plain.ProviderId);
        Assert.True(plain.Arena!.Snapshot);
        Assert.Equal(2, plain.Rows.Count);
        Assert.Equal((66091, 4, ""), (plain.Rows[0].ArenaId, plain.Rows[0].Quantity, plain.Rows[0].Name));

        var list = ProviderDetector.Parse("[{\"grpId\": 66091, \"owned\": 2}]");
        Assert.Equal(2, list.Rows.Single().Quantity);

        Assert.False(ArenaLogParser.LooksLikeArenaLog("Name,Quantity\nLightning Bolt,4\n"));
        Assert.Equal("archidekt", ProviderDetector.Parse("Quantity,Name,Finish\n1,Doom Blade,Normal\n").ProviderId);
    }

    [Fact]
    public void ForcedArenaProviderParsesLogs()
    {
        var parsed = ProviderDetector.Parse("<== EventGetCoursesV2(x)\n{\"Courses\":[{\"CourseDeck\":{\"MainDeck\":[{\"cardId\":7,\"quantity\":2}]}}]}", "arena");
        Assert.Equal(ArenaCollection.ProviderName, parsed.ProviderName);
        Assert.Equal(7, parsed.Rows.Single().ArenaId);
        Assert.Null(parsed.Error);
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
