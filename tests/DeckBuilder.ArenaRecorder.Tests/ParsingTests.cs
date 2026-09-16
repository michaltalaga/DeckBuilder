using System.Globalization;
using System.Text;
using System.Text.Json;
using DeckBuilder.ArenaRecorder.Parsing;

namespace DeckBuilder.ArenaRecorder.Tests;

public class LineSplitterTests
{
    [Fact]
    public void Lines_wait_for_their_line_break_across_chunks()
    {
        var splitter = new LineSplitter();
        var lines = new List<LogLine>();
        var bytes = Encoding.UTF8.GetBytes("first\r\nsecond żółw\nthird");
        var second = new DateTimeOffset(2026, 9, 16, 12, 0, 0, TimeSpan.Zero);
        var third = second.AddSeconds(1);

        // Chunks end between CR and LF, and in the middle of the two bytes of "ż".
        splitter.Feed(bytes.AsSpan(0, 6), null, lines.Add);
        Assert.Empty(lines);
        splitter.Feed(bytes.AsSpan(6, 9), second, lines.Add);
        splitter.Feed(bytes.AsSpan(15), third, lines.Add);
        Assert.Equal(2, lines.Count);
        splitter.Flush(null, lines.Add);

        Assert.Equal(["first", "second żółw", "third"], lines.Select(l => l.Text));
        Assert.Equal([1L, 2L, 3L], lines.Select(l => l.Number));
        Assert.Equal([0L, 7L, 22L], lines.Select(l => l.Offset));
        Assert.Equal([second, third, (DateTimeOffset?)null], lines.Select(l => l.ObservedAt));
        Assert.Equal(bytes.Length, splitter.Consumed);
    }
}

public class LogTimestampsTests
{
    [Theory]
    [InlineData("16.09.2026 16:12:05", "pl-PL")]
    [InlineData("9/16/2026 4:12:05 PM", "en-US")]
    [InlineData("16/09/2026 16:12:05", "en-GB")]
    [InlineData("2026-09-16 16:12:05", "sv-SE")]
    public void Header_timestamps_parse_in_the_culture_that_wrote_them(string text, string culture)
    {
        var info = CultureInfo.GetCultureInfo(culture);
        Assert.True(LogTimestamps.IsTimestamp(text, info));
        Assert.Equal(new DateTime(2026, 9, 16, 16, 12, 5), LogTimestamps.ParseLocal(text, info));
    }

    [Fact]
    public void A_log_from_a_US_machine_still_parses_on_a_Polish_one()
    {
        Assert.Equal(new DateTime(2026, 9, 16, 16, 12, 5), LogTimestamps.ParseLocal("9/16/2026 4:12:05 PM", TestLog.Polish));
    }

    [Theory]
    [InlineData("OnSceneLoaded for MatchScene")]
    [InlineData("STATE CHANGED {\"old\":\"None\"}")]
    [InlineData("12:30")]
    public void Other_text_is_not_a_timestamp(string text)
    {
        Assert.False(LogTimestamps.IsTimestamp(text, TestLog.Polish));
    }

    [Theory]
    [InlineData("\"639251647265324522\"", "2026-09-16T14:12:06.532Z")] // .NET ticks (client messages)
    [InlineData("\"1789567924998\"", "2026-09-16T14:12:04.998Z")]      // Unix ms (match server)
    [InlineData("1789567924998", "2026-09-16T14:12:04.998Z")]
    [InlineData("1789567924", "2026-09-16T14:12:04.000Z")]              // Unix s
    public void Match_message_timestamps_are_ticks_or_unix_time(string json, string expected)
    {
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(expected, LogTimestamps.Format(LogTimestamps.FromPayload(doc.RootElement)!.Value));
    }

    [Fact]
    public void Local_times_convert_with_the_zone_offset()
    {
        Assert.Equal("2026-09-16T14:12:05.000Z", LogTimestamps.Format(LogTimestamps.ToUtc(new DateTime(2026, 9, 16, 16, 12, 5), TestLog.Zone)));
    }
}

public class LogEntryParserTests
{
    private static List<LogEntry> Parse(string text)
    {
        var parser = new LogEntryParser(TestLog.Polish);
        var splitter = new LineSplitter();
        var entries = new List<LogEntry>();
        splitter.Feed(TestLog.Bytes(text), null, line => parser.Push(line, entries));
        splitter.Flush(null, line => parser.Push(line, entries));
        parser.Flush(entries);
        return entries;
    }

    [Fact]
    public void Requests_carry_method_and_envelope()
    {
        var entry = Assert.Single(Parse("""[UnityCrossThreadLogger]==> EventJoin {"id":"abc","request":"{\"EventName\":\"Ladder\"}"}"""));
        Assert.Equal(LogEntryKind.Request, entry.Kind);
        Assert.Equal("EventJoin", entry.Method);
        Assert.Equal("""{"id":"abc","request":"{\"EventName\":\"Ladder\"}"}""", entry.Json);
    }

    [Fact]
    public void Responses_take_the_timestamp_line_before_them_and_the_payload_after()
    {
        var entries = Parse("""
            [UnityCrossThreadLogger]16.09.2026 16:02:06
            <== StartHook(hook-1)
            { "InventoryInfo": { "Gold": 475 } }
            [UnityCrossThreadLogger]16.09.2026 16:04:33
            <== DeckDeleteDeck(delete-1)
            Success
            [UnityCrossThreadLogger]16.09.2026 16:04:34
            <== Empty(empty-1)
            [UnityCrossThreadLogger]==> Next {"id":"next-1","request":"{}"}
            """);

        Assert.Collection(entries,
            e =>
            {
                Assert.Equal((LogEntryKind.Response, "StartHook", "hook-1", "16.09.2026 16:02:06"), (e.Kind, e.Method, e.Id, e.LogTime));
                Assert.Equal("""{ "InventoryInfo": { "Gold": 475 } }""", e.Json);
                Assert.Equal((2L, 2), (e.Line, e.LineCount));
            },
            e => Assert.Equal((LogEntryKind.Response, "DeckDeleteDeck", "Success", (string?)null), (e.Kind, e.Method, e.Text, e.Json)),
            e => Assert.Equal((LogEntryKind.Response, "Empty", (string?)null, (string?)null), (e.Kind, e.Method, e.Text, e.Json)),
            e => Assert.Equal((LogEntryKind.Request, "Next"), (e.Kind, e.Method)));
    }

    [Fact]
    public void Match_messages_collect_pretty_printed_payloads()
    {
        var entries = Parse("""
            [UnityCrossThreadLogger]16.09.2026 16:12:05: Match to PLAYER1: GreToClientEvent
            { "greToClientEvent": { "greToClientMessages": [] } }
            [UnityCrossThreadLogger]16.09.2026 16:12:07: PLAYER1 to Match: ClientToGremessage
            {
              "requestId": 4,
              "payload": {
                "text": "a } in a string { is not a bracket"
              }
            }
            OnSceneUnloaded for PreGameScene
            """);

        Assert.Equal(3, entries.Count);
        Assert.Equal((LogEntryKind.FromMatch, "PLAYER1", "GreToClientEvent", "16.09.2026 16:12:05"), (entries[0].Kind, entries[0].Connection, entries[0].Message, entries[0].LogTime));
        Assert.Equal((LogEntryKind.ToMatch, "ClientToGremessage", 7), (entries[1].Kind, entries[1].Message, entries[1].LineCount));
        Assert.Equal(4, JsonDocument.Parse(entries[1].Json!).RootElement.GetProperty("requestId").GetInt32());
        Assert.Equal((LogEntryKind.Text, "OnSceneUnloaded for PreGameScene"), (entries[2].Kind, entries[2].Text));
    }

    [Fact]
    public void Labeled_json_text_and_loggers()
    {
        var entries = Parse("""
            [UnityCrossThreadLogger]STATE CHANGED {"old":"Playing","new":"MatchCompleted"}
            [TaskLogger]Doorbell response: {"fdURI":"tcp://example:30010"}
            [D3D12 Device Filter] Vendor Name: NVIDIA
            [UnityCrossThreadLogger]Connecting to matchId 3345ca00
            16.09.2026 16:17:17 OnExitMatchScene
            <RI> Initializing input.
            [UnityCrossThreadLogger]Something odd [not json]
            """);

        Assert.Collection(entries,
            e => Assert.Equal((LogEntryKind.Json, "UnityCrossThreadLogger", "STATE CHANGED"), (e.Kind, e.Logger, e.Label)),
            e => Assert.Equal((LogEntryKind.Json, "TaskLogger", "Doorbell response"), (e.Kind, e.Logger, e.Label)),
            e => Assert.Equal((LogEntryKind.Text, "D3D12 Device Filter", "Vendor Name: NVIDIA"), (e.Kind, e.Logger, e.Text)),
            e => Assert.Equal((LogEntryKind.Text, "UnityCrossThreadLogger", "Connecting to matchId 3345ca00"), (e.Kind, e.Logger, e.Text)),
            e => Assert.Equal((LogEntryKind.Text, "16.09.2026 16:17:17", "OnExitMatchScene"), (e.Kind, e.LogTime, e.Text)),
            e => Assert.Equal((LogEntryKind.Text, "<RI> Initializing input."), (e.Kind, e.Text)),
            e => Assert.Equal((LogEntryKind.Text, "Something odd [not json]"), (e.Kind, e.Text)));
    }

    [Fact]
    public void A_payload_cut_off_by_the_next_header_is_kept_with_an_error()
    {
        var entries = Parse("""
            [UnityCrossThreadLogger]16.09.2026 16:12:07: PLAYER1 to Match: ClientToGremessage
            {
              "requestId": 4,
            [UnityCrossThreadLogger]STATE CHANGED {"old":"A","new":"B"}
            """);

        Assert.Equal(2, entries.Count);
        Assert.NotNull(entries[0].Error);
        Assert.Contains("\"requestId\": 4", entries[0].Text);
        Assert.Equal("STATE CHANGED", entries[1].Label);
    }

    [Fact]
    public void Every_line_of_the_sample_log_lands_in_an_entry()
    {
        var text = TestLog.Startup + TestLog.Match;
        var entries = Parse(text);
        var nonBlankLines = text.ReplaceLineEndings("\n").Split('\n').Count(l => l.Trim().Length > 0);
        var timestampLines = entries.Count(e => e.Kind == LogEntryKind.Response);
        Assert.Equal(nonBlankLines, entries.Sum(e => e.LineCount) + timestampLines);
        Assert.DoesNotContain(entries, e => e.Error is not null);
    }
}
