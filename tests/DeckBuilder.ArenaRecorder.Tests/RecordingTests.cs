using System.Text.Json;
using DeckBuilder.ArenaRecorder.Recording;

namespace DeckBuilder.ArenaRecorder.Tests;

public class SessionRecorderTests
{
    private const string SessionId = "2026-09-16_16-01-42";

    [Fact]
    public void A_whole_log_becomes_events_a_match_inventory_and_decks()
    {
        using var workspace = new Workspace();
        File.WriteAllBytes(workspace.LogPath, TestLog.Bytes(TestLog.Startup + TestLog.Match));

        LogWatcher.RecordFile(workspace.Context, workspace.LogPath);

        var directory = workspace.SessionDirectory(SessionId);
        Assert.Equal(File.ReadAllBytes(workspace.LogPath), File.ReadAllBytes(Path.Combine(directory, "Player.log")));

        var events = TestLog.ReadJsonLines(Path.Combine(directory, "events.jsonl"));
        Assert.Equal(Enumerable.Range(1, events.Count).Select(i => (long)i), events.Select(e => e.RootElement.GetProperty("seq").GetInt64()));
        Assert.All(events, e => Assert.True(e.RootElement.TryGetProperty("time", out _)));
        Assert.DoesNotContain(events, e => e.RootElement.TryGetProperty("error", out _));

        var request = events.Single(e => e.RootElement.GetProperty("kind").GetString() == "request" && e.RootElement.GetProperty("method").GetString() == "DeckDeleteDeck").RootElement;
        Assert.Equal("delete-1", request.GetProperty("id").GetString());
        Assert.Equal("deck-2", request.GetProperty("data").GetProperty("DeckId").GetString());

        var response = events.Single(e => e.RootElement.GetProperty("kind").GetString() == "response" && e.RootElement.GetProperty("method").GetString() == "StartHook").RootElement;
        Assert.Equal("2026-09-16T14:02:06.000Z", response.GetProperty("time").GetString());
        Assert.Equal("log", response.GetProperty("timeSource").GetString());

        var mulligan = events.Single(e => e.RootElement.TryGetProperty("message", out var m) && m.GetString() == "ClientToGremessage").RootElement;
        Assert.Equal("2026-09-16T14:12:07.208Z", mulligan.GetProperty("time").GetString());
        Assert.Equal("payload", mulligan.GetProperty("timeSource").GetString());
        Assert.Equal("MulliganOption_AcceptHand", mulligan.GetProperty("data").GetProperty("payload").GetProperty("mulliganResp").GetProperty("decision").GetString());

        using var session = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "session.json")));
        var root = session.RootElement;
        Assert.True(root.GetProperty("ended").GetBoolean());
        Assert.Equal("2026-09-16T14:01:42.000Z", root.GetProperty("startedAt").GetString());
        Assert.Equal("2026.62.50.14123 / 2026.62.50.14123.1316311", root.GetProperty("clientVersion").GetString());
        Assert.True(root.GetProperty("detailedLogs").GetBoolean());
        Assert.Equal("Tester", root.GetProperty("account").GetProperty("screenName").GetString());
        Assert.Equal(events.Count, root.GetProperty("events").GetInt32());

        var summary = Assert.Single(root.GetProperty("matches").EnumerateArray());
        Assert.Equal("win", summary.GetProperty("result").GetString());
        Assert.Equal("Rival", summary.GetProperty("opponent").GetString());
        Assert.Equal("matches/2026-09-16_16-12-05_match-1.json", summary.GetProperty("file").GetString());

        using var match = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "matches", "2026-09-16_16-12-05_match-1.json")));
        var m = match.RootElement;
        Assert.True(m.GetProperty("complete").GetBoolean());
        Assert.Equal(("Ladder", "SuperFormat_Constructed", "win", 1, 0), (m.GetProperty("eventId").GetString(), m.GetProperty("format").GetString(), m.GetProperty("result").GetString(), m.GetProperty("gamesWon").GetInt32(), m.GetProperty("gamesLost").GetInt32()));
        Assert.Equal("Tester", m.GetProperty("player").GetProperty("playerName").GetString());
        Assert.Equal("Rival", m.GetProperty("opponent").GetProperty("playerName").GetString());
        var game = Assert.Single(m.GetProperty("games").EnumerateArray());
        Assert.Equal((1, 7, "win", "ResultReason_Game"), (game.GetProperty("gameNumber").GetInt32(), game.GetProperty("turns").GetInt32(), game.GetProperty("result").GetString(), game.GetProperty("reason").GetString()));
        Assert.Equal("Cats", m.GetProperty("deck").GetProperty("name").GetString());
        Assert.Equal([(93848, 3), (75553, 1)], m.GetProperty("deck").GetProperty("mainDeck").EnumerateArray().Select(c => (c.GetProperty("grpId").GetInt32(), c.GetProperty("quantity").GetInt32())));
        var matchEvents = m.GetProperty("events").EnumerateArray().ToList();
        Assert.Equal("AuthenticateResponse", matchEvents[0].GetProperty("message").GetString());
        Assert.Contains(matchEvents, e => e.TryGetProperty("text", out var t) && t.GetString() == "OnExitMatchScene");
        Assert.DoesNotContain(matchEvents, e => e.GetProperty("kind").GetString() == "request");

        var inventory = TestLog.ReadJsonLines(Path.Combine(directory, "inventory.jsonl"));
        Assert.Equal(["StartHook", "EventClaimPrize"], inventory.Select(i => i.RootElement.GetProperty("source").GetString()));
        var granted = inventory[1].RootElement.GetProperty("inventory").GetProperty("Changes")[0].GetProperty("GrantedCards")[0];
        Assert.Equal(88994, granted.GetProperty("GrpId").GetInt32());

        using var decks = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "decks.json")));
        var deck = Assert.Single(decks.RootElement.GetProperty("decks").EnumerateArray());
        Assert.Equal(("deck-1", "Cats", "Standard"), (deck.GetProperty("deckId").GetString(), deck.GetProperty("name").GetString(), deck.GetProperty("format").GetString()));
        Assert.Equal(3, deck.GetProperty("deck").GetProperty("MainDeck")[0].GetProperty("quantity").GetInt32());

        var latest = workspace.Context.Store.LatestDirectory;
        using var latestInventory = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(latest, "inventory.json")));
        Assert.Equal(725, latestInventory.RootElement.GetProperty("inventory").GetProperty("Gold").GetInt32());
        using var rank = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(latest, "rank.json")));
        Assert.Equal("Silver", rank.RootElement.GetProperty("combined").GetProperty("constructedClass").GetString());
        Assert.True(File.Exists(Path.Combine(latest, "decks.json")));
    }

    [Fact]
    public void Reopening_a_session_rebuilds_the_same_files()
    {
        using var workspace = new Workspace();
        File.WriteAllBytes(workspace.LogPath, TestLog.Bytes(TestLog.Startup + TestLog.Match));
        LogWatcher.RecordFile(workspace.Context, workspace.LogPath);
        var directory = workspace.SessionDirectory(SessionId);
        var before = Snapshot(directory);

        var session = SessionRecorder.Open(workspace.Context, SessionIdentifier.OfArchivedSession(workspace.Context, SessionId), source: null);
        session.Close(session.WasEnded);

        Assert.Equal(before, Snapshot(directory));
    }

    [Fact]
    public void An_old_log_does_not_replace_newer_latest_files()
    {
        using var workspace = new Workspace();
        var newer = Path.Combine(workspace.Root, "newer.log");
        var older = Path.Combine(workspace.Root, "older.log");
        File.WriteAllBytes(newer, TestLog.Bytes(TestLog.NextStartup));
        File.WriteAllBytes(older, TestLog.Bytes(TestLog.Startup));

        LogWatcher.RecordFile(workspace.Context, newer);
        LogWatcher.RecordFile(workspace.Context, older);

        using var inventory = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(workspace.Context.Store.LatestDirectory, "inventory.json")));
        Assert.Equal("2026-09-16_22-30-00", inventory.RootElement.GetProperty("session").GetString());
        Assert.Equal(725, inventory.RootElement.GetProperty("inventory").GetProperty("Gold").GetInt32());
    }

    internal static Dictionary<string, string> Snapshot(string directory)
        => Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
            .ToDictionary(path => Path.GetRelativePath(directory, path), File.ReadAllText);
}

public class LogWatcherTests
{
    private const string FirstSession = "2026-09-16_16-01-42";
    private const string SecondSession = "2026-09-16_22-30-00";

    [Fact]
    public void Following_records_live_lines_with_the_time_they_were_read()
    {
        using var workspace = new Workspace();
        workspace.Write(TestLog.Startup);
        using var watcher = new LogWatcher(workspace.Context, workspace.LogPath);
        watcher.Start();
        Assert.Equal(FirstSession, watcher.Session!.Identity.Id);

        workspace.Clock.Now = new DateTimeOffset(2026, 9, 16, 14, 12, 30, TimeSpan.Zero);
        var (first, second) = SplitInsideMatch(TestLog.Match);
        workspace.Write(first);
        Assert.True(watcher.Poll());
        Assert.False(watcher.Poll());
        workspace.Clock.Now = workspace.Clock.Now.AddMinutes(3);
        workspace.Write(second);
        Assert.True(watcher.Poll());
        watcher.Stop();

        var directory = workspace.SessionDirectory(FirstSession);
        var events = TestLog.ReadJsonLines(Path.Combine(directory, "events.jsonl"));
        Assert.DoesNotContain(events.Take(5), e => e.RootElement.TryGetProperty("observedAt", out _));
        var claim = events.Single(e => e.RootElement.TryGetProperty("method", out var m) && m.GetString() == "EventClaimPrize" && e.RootElement.GetProperty("kind").GetString() == "request").RootElement;
        Assert.Equal("2026-09-16T14:15:30.000Z", claim.GetProperty("observedAt").GetString());
        Assert.Equal("observed", claim.GetProperty("timeSource").GetString());

        Assert.Contains(workspace.Reporter.Happenings, h => h.StartsWith("Match started: Tester vs Rival · Ladder · deck \"Cats\"", StringComparison.Ordinal));
        Assert.Contains(workspace.Reporter.Happenings, h => h.StartsWith("Match over: win 1-0 vs Rival (Game)", StringComparison.Ordinal));
        Assert.Contains(workspace.Reporter.Happenings, h => h == "Inventory (EventReward): +250 gold, 1 card");
        Assert.Single(Directory.GetFiles(Path.Combine(directory, "matches")));

        using var session = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "session.json")));
        Assert.False(session.RootElement.GetProperty("ended").GetBoolean());
        Assert.Equal(2, File.ReadAllLines(Path.Combine(directory, "reads.jsonl")).Length);
    }

    [Fact]
    public void A_match_file_is_written_when_the_match_ends_and_again_when_the_end_screen_closes()
    {
        using var workspace = new Workspace();
        workspace.Write(TestLog.Startup);
        using var watcher = new LogWatcher(workspace.Context, workspace.LogPath);
        watcher.Start();

        var endScreen = TestLog.Match.IndexOf("[UnityCrossThreadLogger]STATE CHANGED {\"old\":\"Playing\"", StringComparison.Ordinal);
        workspace.Write(TestLog.Match[..endScreen]);
        watcher.Poll();
        var path = Path.Combine(workspace.SessionDirectory(FirstSession), "matches", "2026-09-16_16-12-05_match-1.json");
        int EventCount()
        {
            using var match = JsonDocument.Parse(File.ReadAllBytes(path));
            Assert.Equal("win", match.RootElement.GetProperty("result").GetString());
            return match.RootElement.GetProperty("events").GetArrayLength();
        }
        var atEnd = EventCount();

        workspace.Write(TestLog.Match[endScreen..]);
        watcher.Poll();
        Assert.Equal(atEnd + 2, EventCount()); // STATE CHANGED and OnExitMatchScene
        watcher.Stop();

        using var session = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(workspace.SessionDirectory(FirstSession), "session.json")));
        Assert.Equal(atEnd + 2, Assert.Single(session.RootElement.GetProperty("matches").EnumerateArray()).GetProperty("events").GetInt32());
    }

    [Fact]
    public void Restarting_the_recorder_resumes_without_duplicates_and_keeps_read_times()
    {
        using var workspace = new Workspace();
        workspace.Write(TestLog.Startup);
        using (var watcher = new LogWatcher(workspace.Context, workspace.LogPath))
        {
            watcher.Start();
            workspace.Clock.Now = new DateTimeOffset(2026, 9, 16, 14, 12, 30, TimeSpan.Zero);
            workspace.Write(TestLog.Match);
            watcher.Poll();
            watcher.Stop();
        }
        var directory = workspace.SessionDirectory(FirstSession);
        var recorded = SessionRecorderTests.Snapshot(directory);

        using (var watcher = new LogWatcher(workspace.Context, workspace.LogPath))
        {
            workspace.Clock.Now = workspace.Clock.Now.AddHours(1);
            watcher.Start();
            watcher.Stop();
        }

        Assert.Equal(recorded, SessionRecorderTests.Snapshot(directory));
        Assert.Contains(workspace.Reporter.Messages, m => m.StartsWith($"Session {FirstSession}: resumed", StringComparison.Ordinal));
        Assert.Single(workspace.Reporter.Happenings, h => h.StartsWith("Match over:", StringComparison.Ordinal));
    }

    [Fact]
    public void When_Arena_restarts_the_unread_end_comes_from_Player_prev_log()
    {
        using var workspace = new Workspace();
        workspace.Write(TestLog.Startup);
        using var watcher = new LogWatcher(workspace.Context, workspace.LogPath);
        watcher.Start();

        // Arena writes the match and exits; before the next poll it starts again.
        workspace.Write(TestLog.Match);
        workspace.RestartArena(TestLog.NextStartup);
        Assert.True(watcher.Poll());
        Assert.Equal(SecondSession, watcher.Session!.Identity.Id);
        watcher.Stop();

        var first = workspace.SessionDirectory(FirstSession);
        Assert.Equal(File.ReadAllBytes(workspace.PreviousLogPath), File.ReadAllBytes(Path.Combine(first, "Player.log")));
        using (var session = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(first, "session.json"))))
        {
            Assert.True(session.RootElement.GetProperty("ended").GetBoolean());
            Assert.Single(session.RootElement.GetProperty("matches").EnumerateArray());
        }
        Assert.Equal(File.ReadAllBytes(workspace.LogPath), File.ReadAllBytes(Path.Combine(workspace.SessionDirectory(SecondSession), "Player.log")));
        Assert.Contains(workspace.Reporter.Happenings, h => h == $"Arena started: new session {SecondSession}");
    }

    [Fact]
    public void When_Arena_quits_the_session_ends_and_an_unfinished_match_is_written()
    {
        using var workspace = new Workspace();
        workspace.Write(TestLog.Startup);
        using var watcher = new LogWatcher(workspace.Context, workspace.LogPath);
        watcher.Start();

        var unfinished = TestLog.Match[..TestLog.Match.IndexOf("[UnityCrossThreadLogger]16.09.2026 16:15:00", StringComparison.Ordinal)];
        workspace.Write(unfinished + """
            WwiseUnity: (LOG) Sound engine terminated successfully.
            [UnityCrossThreadLogger]FrontDoorConnection.Close(reason = "OnDestroy")
            Input System module state changed to: ShutdownInProgress.
            Input System polling thread exited.
            Input System module state changed to: Shutdown.

            """);
        Assert.True(watcher.Poll());
        Assert.Null(watcher.Session);
        Assert.Contains(workspace.Reporter.Happenings, h => h.StartsWith($"Arena closed: session {FirstSession} ended", StringComparison.Ordinal));

        var directory = workspace.SessionDirectory(FirstSession);
        using (var session = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "session.json"))))
        {
            Assert.True(session.RootElement.GetProperty("ended").GetBoolean());
            var match = Assert.Single(session.RootElement.GetProperty("matches").EnumerateArray());
            Assert.False(match.GetProperty("complete").GetBoolean());
        }

        // The closed log is left alone until Arena starts again.
        var files = SessionRecorderTests.Snapshot(directory);
        Assert.False(watcher.Poll());
        Assert.Null(watcher.Session);
        Assert.Equal(files, SessionRecorderTests.Snapshot(directory));

        workspace.RestartArena(TestLog.NextStartup);
        Assert.True(watcher.Poll());
        Assert.Equal(SecondSession, watcher.Session!.Identity.Id);
        watcher.Stop();
    }

    [Fact]
    public void Player_prev_log_is_recorded_once()
    {
        using var workspace = new Workspace();
        File.WriteAllBytes(workspace.PreviousLogPath, TestLog.Bytes(TestLog.Startup + TestLog.Match));
        workspace.Write(TestLog.NextStartup);

        using (var watcher = new LogWatcher(workspace.Context, workspace.LogPath))
        {
            watcher.Start();
            watcher.Stop();
        }
        using (var watcher = new LogWatcher(workspace.Context, workspace.LogPath))
        {
            watcher.Start();
            watcher.Stop();
        }

        Assert.Equal([FirstSession, SecondSession], workspace.Context.Store.SessionIds());
        Assert.Single(workspace.Reporter.Messages, m => m.StartsWith($"Session {FirstSession}: recorded", StringComparison.Ordinal));
        Assert.Single(workspace.Reporter.Messages, m => m == $"Session {FirstSession}: Player-prev.log is already recorded.");
    }

    [Fact]
    public void A_different_log_with_the_same_start_time_gets_its_own_session()
    {
        using var workspace = new Workspace();
        var one = Path.Combine(workspace.Root, "one.log");
        var two = Path.Combine(workspace.Root, "two.log");
        File.WriteAllBytes(one, TestLog.Bytes(TestLog.Startup));
        File.WriteAllBytes(two, TestLog.Bytes(TestLog.Startup.Replace("Mono path", "Mono Path", StringComparison.Ordinal)));

        LogWatcher.RecordFile(workspace.Context, one);
        LogWatcher.RecordFile(workspace.Context, two);

        Assert.Equal([FirstSession, FirstSession + "_2"], workspace.Context.Store.SessionIds());
        Assert.Equal(File.ReadAllBytes(one), File.ReadAllBytes(Path.Combine(workspace.SessionDirectory(FirstSession), "Player.log")));
    }

    [Fact]
    public void Waits_for_the_log_to_appear()
    {
        using var workspace = new Workspace();
        using var watcher = new LogWatcher(workspace.Context, workspace.LogPath);
        watcher.Start();
        Assert.Null(watcher.Session);
        Assert.False(watcher.Poll());
        Assert.Single(workspace.Reporter.Messages, m => m.StartsWith("Waiting for", StringComparison.Ordinal));

        var startup = TestLog.Startup.ReplaceLineEndings("\n");
        var firstLine = startup.IndexOf('\n') + 1;
        workspace.Write(startup[..firstLine]);
        Assert.False(watcher.Poll());
        Assert.Null(watcher.Session);

        workspace.Write(startup[firstLine..]);
        Assert.True(watcher.Poll());
        Assert.Equal(FirstSession, watcher.Session!.Identity.Id);
        watcher.Stop();
    }

    /// <summary>Cuts the match text in the middle of the pretty-printed client message.</summary>
    private static (string First, string Second) SplitInsideMatch(string text)
    {
        var at = text.IndexOf("\"transactionId\": \"t5\"", StringComparison.Ordinal);
        return (text[..at], text[at..]);
    }
}
