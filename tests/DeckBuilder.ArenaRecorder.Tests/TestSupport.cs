using System.Globalization;
using System.Text;
using System.Text.Json;
using DeckBuilder.ArenaRecorder.Recording;

namespace DeckBuilder.ArenaRecorder.Tests;

/// <summary>A Player.log in the shapes the 2026 client writes, with made-up players and ids.</summary>
public static class TestLog
{
    public static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    /// <summary>UTC+2 without daylight saving, so expectations do not depend on the machine.</summary>
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("Test+2", TimeSpan.FromHours(2), "Test+2", "Test+2");

    public const string Startup = """
        Mono path[0] = 'C:/Program Files/MTGA/MTGA_Data/Managed'
        Initialize engine version: 6000.3.14f1 (d68c3f99a318)
        DETAILED LOGS: ENABLED
        Startup Timestamp: 16.09.2026 16:01:42
        Version: 2026.62.50.14123 / 2026.62.50.14123.1316311 /
        [TaskLogger]Doorbell response: {"fdURI":"tcp://frontdoor.example:30010"}
        [UnityCrossThreadLogger]==> StartHook {"id":"hook-1","request":"{ }"}
        [UnityCrossThreadLogger]16.09.2026 16:02:06
        <== StartHook(hook-1)
        { "InventoryInfo": { "SeqId": 1, "Gems": 20, "Gold": 475, "WildCardCommons": 30 }, "DeckSummaries": [ { "DeckIdInternal": "deck-1", "Name": "Cats", "Attributes": [ { "name": "Format", "value": "Standard" } ] }, { "DeckIdInternal": "deck-2", "Name": "Old", "Attributes": [] } ], "DecksInternal": { "deck-1": { "MainDeck": [ { "cardId": 93848, "quantity": 3 } ] }, "deck-2": { "MainDeck": [] } } }
        [UnityCrossThreadLogger]==> RankGetCombinedRankInfo {"id":"rank-1","request":"{}"}
        [UnityCrossThreadLogger]16.09.2026 16:02:07
        <== RankGetCombinedRankInfo(rank-1)
        {"constructedSeasonOrdinal":93,"constructedClass":"Silver","constructedLevel":2,"constructedMatchesWon":36,"constructedMatchesLost":42,"limitedSeasonOrdinal":93,"limitedLevel":4}
        [UnityCrossThreadLogger]==> DeckDeleteDeck {"id":"delete-1","request":"{\"DeckId\":\"deck-2\"}"}
        [UnityCrossThreadLogger]16.09.2026 16:04:33
        <== DeckDeleteDeck(delete-1)
        Success

        """;

    public const string Match = """
        [UnityCrossThreadLogger]==> EventSetDeckV3 {"id":"set-1","request":"{\"EventName\":\"Ladder\",\"Summary\":{\"DeckId\":\"deck-1\",\"Name\":\"Cats\"},\"Deck\":{\"MainDeck\":[{\"cardId\":93848,\"quantity\":3}]}}"}
        [UnityCrossThreadLogger]16.09.2026 16:11:53
        <== EventSetDeckV3(set-1)
        {"CourseId":"course-1","InternalEventName":"Ladder","CurrentModule":"CreateMatch","CourseDeckSummary":{"DeckId":"deck-1","Name":"Cats"}}
        OnSceneLoaded for PreGameScene
        [UnityCrossThreadLogger]16.09.2026 16:12:05: Match to PLAYER1: AuthenticateResponse
        { "transactionId": "t1", "requestId": 1, "timestamp": "639251647246065932", "authenticateResponse": { "clientId": "PLAYER1", "sessionId": "s1", "screenName": "Tester" } }
        [UnityCrossThreadLogger]STATE CHANGED {"old":"None","new":"ConnectedToMatchDoor"}
        [UnityCrossThreadLogger]Connecting to matchId match-1
        [UnityCrossThreadLogger]16.09.2026 16:12:05: Match to PLAYER1: GreToClientEvent
        { "transactionId": "t2", "requestId": 2, "timestamp": "1789567924998", "greToClientEvent": { "greToClientMessages": [ { "type": "GREMessageType_ConnectResp", "systemSeatIds": [ 2 ], "msgId": 1, "connectResp": { "status": "ConnectionStatus_Success", "deckMessage": { "deckCards": [ 93848, 93848, 93848, 75553 ], "sideboardCards": [] } } } ] } }
        [UnityCrossThreadLogger]16.09.2026 16:12:05: Match to PLAYER1: MatchGameRoomStateChangedEvent
        { "transactionId": "t3", "requestId": 2, "timestamp": "1789567925215", "matchGameRoomStateChangedEvent": { "gameRoomInfo": { "gameRoomConfig": { "reservedPlayers": [ { "userId": "OPPONENT", "playerName": "Rival", "systemSeatId": 1, "teamId": 1, "eventId": "Ladder" }, { "userId": "PLAYER1", "playerName": "Tester", "systemSeatId": 2, "teamId": 2, "eventId": "Ladder" } ], "matchId": "match-1" }, "stateType": "MatchGameRoomStateType_Playing" } } }
        [UnityCrossThreadLogger]16.09.2026 16:12:06: Match to PLAYER1: GreToClientEvent
        { "transactionId": "t4", "requestId": 3, "timestamp": "1789567926365", "greToClientEvent": { "greToClientMessages": [ { "type": "GREMessageType_GameStateMessage", "systemSeatIds": [ 2 ], "msgId": 4, "gameStateId": 1, "gameStateMessage": { "type": "GameStateType_Full", "gameStateId": 1, "gameInfo": { "matchID": "match-1", "gameNumber": 1, "stage": "GameStage_Start", "superFormat": "SuperFormat_Constructed", "matchWinCondition": "MatchWinCondition_SingleElimination" }, "turnInfo": { "turnNumber": 1, "activePlayer": 2 } } } ] } }
        [UnityCrossThreadLogger]16.09.2026 16:12:07: PLAYER1 to Match: ClientToGremessage
        {
          "requestId": 4,
          "clientToMatchServiceMessageType": "ClientToMatchServiceMessageType_ClientToGREMessage",
          "timestamp": "639251647272089576",
          "transactionId": "t5",
          "payload": {
            "type": "ClientMessageType_MulliganResp",
            "mulliganResp": {
              "decision": "MulliganOption_AcceptHand"
            }
          }
        }
        [UnityCrossThreadLogger]16.09.2026 16:15:00: Match to PLAYER1: GreToClientEvent
        { "transactionId": "t6", "requestId": 9, "timestamp": "1789568100000", "greToClientEvent": { "greToClientMessages": [ { "type": "GREMessageType_GameStateMessage", "systemSeatIds": [ 2 ], "gameStateMessage": { "type": "GameStateType_Diff", "gameStateId": 50, "turnInfo": { "turnNumber": 7 }, "gameInfo": { "matchID": "match-1", "gameNumber": 1, "stage": "GameStage_GameOver", "results": [ { "scope": "MatchScope_Game", "result": "ResultType_WinLoss", "winningTeamId": 2, "reason": "ResultReason_Game" } ] } } } ] } }
        [UnityCrossThreadLogger]16.09.2026 16:15:01: Match to PLAYER1: MatchGameRoomStateChangedEvent
        { "transactionId": "t7", "requestId": 10, "timestamp": "1789568101000", "matchGameRoomStateChangedEvent": { "gameRoomInfo": { "gameRoomConfig": { "reservedPlayers": [ { "userId": "OPPONENT", "playerName": "Rival", "systemSeatId": 1, "teamId": 1, "eventId": "Ladder" }, { "userId": "PLAYER1", "playerName": "Tester", "systemSeatId": 2, "teamId": 2, "eventId": "Ladder" } ], "matchId": "match-1" }, "stateType": "MatchGameRoomStateType_MatchCompleted", "finalMatchResult": { "matchId": "match-1", "matchCompletedReason": "MatchCompletedReasonType_Success", "resultList": [ { "scope": "MatchScope_Game", "result": "ResultType_WinLoss", "winningTeamId": 2, "reason": "ResultReason_Game" }, { "scope": "MatchScope_Match", "result": "ResultType_WinLoss", "winningTeamId": 2, "reason": "ResultReason_Game" } ] } } } }
        [UnityCrossThreadLogger]STATE CHANGED {"old":"Playing","new":"MatchCompleted"}
        16.09.2026 16:15:05 OnExitMatchScene
        [UnityCrossThreadLogger]==> EventClaimPrize {"id":"prize-1","request":"{\"EventName\":\"Ladder\"}"}
        [UnityCrossThreadLogger]16.09.2026 16:15:10
        <== EventClaimPrize(prize-1)
        {"Course":{"CourseId":"course-1","InternalEventName":"Ladder"},"InventoryInfo":{"SeqId":2,"Gems":20,"Gold":725,"Changes":[{"Source":"EventReward","SourceId":"course-1","InventoryGold":250,"GrantedCards":[{"GrpId":88994,"CardAdded":true,"SetCode":"MKM"}]}]}}

        """;

    /// <summary>A second Arena run: same machine, a later start.</summary>
    public const string NextStartup = """
        Mono path[0] = 'C:/Program Files/MTGA/MTGA_Data/Managed'
        Initialize engine version: 6000.3.14f1 (d68c3f99a318)
        DETAILED LOGS: ENABLED
        Startup Timestamp: 16.09.2026 22:30:00
        Version: 2026.62.50.14123 / 2026.62.50.14123.1316311 /
        [UnityCrossThreadLogger]==> StartHook {"id":"hook-2","request":"{ }"}
        [UnityCrossThreadLogger]16.09.2026 22:30:10
        <== StartHook(hook-2)
        { "InventoryInfo": { "SeqId": 1, "Gems": 20, "Gold": 725, "WildCardCommons": 30 }, "DeckSummaries": [ { "DeckIdInternal": "deck-1", "Name": "Cats", "Attributes": [] } ] }

        """;

    public static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text.ReplaceLineEndings("\n"));

    public static List<JsonDocument> ReadJsonLines(string path)
        => File.ReadAllLines(path).Where(line => line.Length > 0).Select(line => JsonDocument.Parse(line)).ToList();
}

public sealed class ListReporter : IReporter
{
    public List<string> Messages { get; } = [];

    public List<string> Happenings { get; } = [];

    public void Info(string message) => Messages.Add(message);

    public void Warning(string message) => Messages.Add("WARNING " + message);

    public void Happened(DateTimeOffset? time, string message) => Happenings.Add(message);
}

public sealed class ManualClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>A scratch folder with an Arena log folder and a recordings folder, removed afterwards.</summary>
public sealed class Workspace : IDisposable
{
    public Workspace()
    {
        Root = Path.Combine(Path.GetTempPath(), "arena-recorder-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(LogDirectory);
        Reporter = new ListReporter();
        Clock = new ManualClock(new DateTimeOffset(2026, 9, 16, 20, 0, 0, TimeSpan.Zero));
        Context = new RecorderContext(new DataStore(Path.Combine(Root, "recordings")), Reporter, TestLog.Polish, TestLog.Zone, Clock);
    }

    public string Root { get; }

    public string LogDirectory => Path.Combine(Root, "MTGA");

    public string LogPath => Path.Combine(LogDirectory, "Player.log");

    public string PreviousLogPath => Path.Combine(LogDirectory, "Player-prev.log");

    public ListReporter Reporter { get; }

    public ManualClock Clock { get; }

    public RecorderContext Context { get; }

    public string SessionDirectory(string id) => Context.Store.SessionDirectory(id);

    /// <summary>Appends to Player.log the way Arena does, leaving the file open to other readers.</summary>
    public void Write(string text)
    {
        using var stream = new FileStream(LogPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        stream.Write(TestLog.Bytes(text));
    }

    /// <summary>What Arena does at start: Player.log becomes Player-prev.log and a new log begins.</summary>
    public void RestartArena(string firstText)
    {
        File.Move(LogPath, PreviousLogPath, overwrite: true);
        Write(firstText);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // A file still open on a failing test; the temp folder gets cleaned eventually.
        }
    }
}
