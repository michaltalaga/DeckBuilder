using System.Globalization;
using System.Text.Json;
using DeckBuilder.ArenaRecorder.Parsing;

namespace DeckBuilder.ArenaRecorder.Recording;

/// <summary>A recorded match as listed in session.json.</summary>
public sealed record MatchSummary(
    string MatchId, string File, DateTimeOffset? StartedAt, DateTimeOffset? EndedAt, string? EventId,
    string? Opponent, string? Result, int GamesWon, int GamesLost, bool Complete, int Events);

/// <summary>
/// Cuts the event stream into matches and writes each one to matches/&lt;start&gt;_&lt;matchId&gt;.json with
/// everything that happened in it: the match-server messages both ways (game states, annotations,
/// the player's decisions, timers, UI events), plus the lines logged in between.
/// A match opens with the match-server authentication (or "Connecting to matchId") and ends with
/// the room state carrying finalMatchResult, when its file is written; lines up to the client's
/// next front-door call still belong to it (the end screen) and the file is written again with
/// them. A match that never completes is written when Arena returns home (StartHook) or the
/// session ends, with "complete": false.
/// </summary>
public sealed class MatchTracker(string sessionId, string sessionDirectory, TimeZoneInfo zone, IReporter reporter)
{
    private const string ConnectingPrefix = "Connecting to matchId ";

    private readonly List<MatchSummary> _matches = [];
    private readonly Dictionary<string, (string? DeckId, string? Name)> _courseDecks = new(StringComparer.Ordinal);
    private OpenMatch? _current;

    public IReadOnlyList<MatchSummary> Matches => _matches;

    /// <summary>Goes up every time a match file is written.</summary>
    public int Version { get; private set; }

    /// <summary>The player's account id (the match server's client id), once a match has been joined.</summary>
    public string? ClientId { get; private set; }

    public string? ScreenName { get; private set; }

    public void Observe(RecordedEvent e)
    {
        switch (e.Kind)
        {
            case LogEntryKind.Request or LogEntryKind.Response:
                ReadCourseDecks(e);
                if (_current is { Completed: true } || _current is not null && e.Is(LogEntryKind.Request, "StartHook")) Close();
                _current?.Add(e);
                break;

            case LogEntryKind.FromMatch:
                if (e.Entry.Message == "AuthenticateResponse")
                {
                    if (_current is { Completed: true }) Close();
                    ReadAuthentication(e);
                }
                if (MatchIdOf(e) is { } matchId) SwitchTo(matchId);
                _current ??= new OpenMatch();
                _current.Add(e);
                ReadMatchMessage(e);
                break;

            case LogEntryKind.ToMatch:
                _current?.Add(e);
                break;

            default:
                if (e is { Kind: LogEntryKind.Text, Text: { } text } && e.Entry.Logger == "UnityCrossThreadLogger" && text.StartsWith(ConnectingPrefix, StringComparison.Ordinal))
                {
                    SwitchTo(text[ConnectingPrefix.Length..].Trim());
                }
                _current?.Add(e);
                break;
        }
    }

    /// <summary>Writes the match still open, complete or not. Call when the session ends or recording stops.</summary>
    public void Close()
    {
        if (_current is null) return;
        var match = _current;
        _current = null;
        if (match.MatchId is not null) Save(match);
    }

    private void Save(OpenMatch match)
    {
        var summary = Write(match);
        if (match.SummaryIndex is { } index) _matches[index] = summary;
        else
        {
            match.SummaryIndex = _matches.Count;
            _matches.Add(summary);
        }
        Version++;
    }

    /// <summary>Makes <paramref name="matchId"/> the open match: names an unnamed one, or closes a different one.</summary>
    private void SwitchTo(string matchId)
    {
        if (_current?.MatchId is null)
        {
            (_current ??= new OpenMatch()).MatchId = matchId;
            return;
        }
        if (_current.MatchId == matchId) return;
        Close();
        _current = new OpenMatch { MatchId = matchId };
    }

    private void ReadAuthentication(RecordedEvent e)
    {
        if (!e.Data.TryGet("authenticateResponse", out var auth)) return;
        ClientId = auth.GetStringOrNull("clientId") ?? ClientId;
        ScreenName = auth.GetStringOrNull("screenName") ?? ScreenName;
    }

    private static string? MatchIdOf(RecordedEvent e)
    {
        var data = e.Data;
        if (data.TryGet("matchGameRoomStateChangedEvent", out var room)
            && room.TryGet("gameRoomInfo", out var info) && info.TryGet("gameRoomConfig", out var config))
            return config.GetStringOrNull("matchId");
        if (data.TryGet("greToClientEvent", out var gre) && gre.TryGet("greToClientMessages", out var messages) && messages.ValueKind == JsonValueKind.Array)
        {
            foreach (var message in messages.EnumerateArray())
            {
                if (message.TryGet("gameStateMessage", out var state) && state.TryGet("gameInfo", out var gameInfo) && gameInfo.GetStringOrNull("matchID") is { } id)
                    return id;
            }
        }
        return null;
    }

    private void ReadMatchMessage(RecordedEvent e)
    {
        var match = _current!;
        var data = e.Data;
        if (data.TryGet("matchGameRoomStateChangedEvent", out var room) && room.TryGet("gameRoomInfo", out var info))
        {
            if (info.TryGet("gameRoomConfig", out var config) && config.TryGet("reservedPlayers", out var players) && players.ValueKind == JsonValueKind.Array)
            {
                match.Players = players.Clone();
                match.EventId ??= players.EnumerateArray().Select(p => p.GetStringOrNull("eventId")).FirstOrDefault(id => id is not null);
                if (match.EventId is not null && _courseDecks.TryGetValue(match.EventId, out var deck)) match.CourseDeck ??= deck;
            }
            var state = info.GetStringOrNull("stateType");
            if (state == "MatchGameRoomStateType_Playing")
            {
                match.StartedAt ??= e.Time;
                if (e.IsLive && !match.AnnouncedStart)
                {
                    match.AnnouncedStart = true;
                    reporter.Happened(e.Time, $"Match started: {Describe(match.Me(ClientId, ScreenName))} vs {Describe(match.Opponent(ClientId, ScreenName))}"
                        + (match.EventId is null ? "" : $" · {match.EventId}")
                        + (match.CourseDeck?.Name is { } deckName ? $" · deck \"{deckName}\"" : ""));
                }
            }
            if (info.TryGet("finalMatchResult", out var final))
            {
                match.FinalResult = final.Clone();
                match.Completed = true;
                match.EndedAt = e.Time;
                if (match.MatchId is not null) Save(match);
                if (e.IsLive) reporter.Happened(e.Time, DescribeResult(match));
            }
        }

        if (data.TryGet("greToClientEvent", out var gre) && gre.TryGet("greToClientMessages", out var messages) && messages.ValueKind == JsonValueKind.Array)
        {
            foreach (var message in messages.EnumerateArray()) ReadGameMessage(match, message, e.Time);
        }
    }

    private static void ReadGameMessage(OpenMatch match, JsonElement message, DateTimeOffset? time)
    {
        if (message.TryGet("connectResp", out var connect) && connect.TryGet("deckMessage", out var deck))
        {
            match.MainDeck = Group(deck, "deckCards");
            match.Sideboard = Group(deck, "sideboardCards");
            if (message.TryGet("systemSeatIds", out var seats) && seats.ValueKind == JsonValueKind.Array && seats.GetArrayLength() > 0 && seats[0].TryGetInt32(out var seat))
                match.SeatId ??= seat;
        }
        if (!message.TryGet("gameStateMessage", out var state)) return;
        if (state.TryGet("gameInfo", out var gameInfo))
        {
            match.Format ??= gameInfo.GetStringOrNull("superFormat");
            match.WinCondition ??= gameInfo.GetStringOrNull("matchWinCondition");
            if (gameInfo.TryGet("gameNumber", out var number) && number.TryGetInt32(out var gameNumber))
            {
                match.CurrentGame = gameNumber;
                var game = match.Game(gameNumber);
                game.StartedAt ??= time;
                if (gameInfo.GetStringOrNull("stage") == "GameStage_GameOver")
                {
                    game.EndedAt ??= time;
                    if (gameInfo.TryGet("results", out var results) && results.ValueKind == JsonValueKind.Array)
                        game.Result ??= results.EnumerateArray().Where(r => r.GetStringOrNull("scope") == "MatchScope_Game").Select(r => r.Clone()).Cast<JsonElement?>().FirstOrDefault();
                }
            }
        }
        if (match.CurrentGame > 0 && state.TryGet("turnInfo", out var turn) && turn.TryGet("turnNumber", out var turnNumber) && turnNumber.TryGetInt32(out var turns))
        {
            var game = match.Game(match.CurrentGame);
            game.Turns = Math.Max(game.Turns, turns);
        }
    }

    private void ReadCourseDecks(RecordedEvent e)
    {
        var data = e.Data;
        if (e.Is(LogEntryKind.Request, "EventSetDeckV3"))
        {
            if (data.GetStringOrNull("EventName") is { } eventName && data.TryGet("Summary", out var summary))
                _courseDecks[eventName] = (summary.GetStringOrNull("DeckId"), summary.GetStringOrNull("Name"));
        }
        else if (e.Kind == LogEntryKind.Response && data.ValueKind == JsonValueKind.Object)
        {
            var courses = data.TryGet("Courses", out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray().ToList()
                : data.TryGet("Course", out var single) ? [single]
                : e.Entry.Method == "EventSetDeckV3" ? [data] : [];
            foreach (var course in courses)
            {
                if (course.GetStringOrNull("InternalEventName") is { } eventName && course.TryGet("CourseDeckSummary", out var summary) && summary.GetStringOrNull("DeckId") is { } deckId)
                    _courseDecks[eventName] = (deckId, summary.GetStringOrNull("Name"));
            }
        }
    }

    private MatchSummary Write(OpenMatch match)
    {
        var me = match.Me(ClientId, ScreenName);
        var opponent = match.Opponent(ClientId, ScreenName);
        var myTeam = me?.GetIntOrNull("teamId");
        var (result, reason) = Outcome(match.MatchResult(), myTeam);
        var games = match.GameResults(myTeam);
        var started = match.StartedAt ?? match.FirstTime;
        var name = (started is { } s ? TimeZoneInfo.ConvertTime(s, zone).ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + "_" : "") + match.MatchId + ".json";
        var relative = Path.Combine("matches", name);

        JsonFiles.WriteAtomically(Path.Combine(sessionDirectory, relative), writer =>
        {
            writer.WriteNumber("schema", 1);
            writer.WriteString("matchId", match.MatchId);
            writer.WriteString("session", sessionId);
            writer.WriteBoolean("complete", match.Completed);
            writer.WriteTime("startedAt", started);
            writer.WriteTime("endedAt", match.EndedAt ?? match.LastTime);
            writer.WriteOptional("eventId", match.EventId);
            writer.WriteOptional("format", match.Format);
            writer.WriteOptional("winCondition", match.WinCondition);
            writer.WriteOptional("result", result);
            writer.WriteOptional("reason", reason);
            writer.WriteNumber("gamesWon", games.Count(g => g.Result == "win"));
            writer.WriteNumber("gamesLost", games.Count(g => g.Result == "loss"));
            WriteElement(writer, "player", me);
            WriteElement(writer, "opponent", opponent);
            writer.WriteStartArray("games");
            foreach (var game in games)
            {
                writer.WriteStartObject();
                writer.WriteNumber("gameNumber", game.Number);
                writer.WriteTime("startedAt", game.StartedAt);
                writer.WriteTime("endedAt", game.EndedAt);
                if (game.Turns > 0) writer.WriteNumber("turns", game.Turns);
                writer.WriteOptional("result", game.Result);
                writer.WriteOptional("reason", game.Reason);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartObject("deck");
            writer.WriteOptional("deckId", match.CourseDeck?.DeckId);
            writer.WriteOptional("name", match.CourseDeck?.Name);
            WriteCards(writer, "mainDeck", match.MainDeck);
            WriteCards(writer, "sideboard", match.Sideboard);
            writer.WriteEndObject();
            WriteElement(writer, "players", match.Players);
            WriteElement(writer, "finalMatchResult", match.FinalResult);
        }, "events", match.Events);

        return new MatchSummary(match.MatchId!, relative.Replace('\\', '/'), started, match.EndedAt ?? match.LastTime, match.EventId,
            opponent?.GetStringOrNull("playerName"), result, games.Count(g => g.Result == "win"), games.Count(g => g.Result == "loss"),
            match.Completed, match.Events.Count);
    }

    private string DescribeResult(OpenMatch match)
    {
        var me = match.Me(ClientId, ScreenName);
        var myTeam = me?.GetIntOrNull("teamId");
        var (result, reason) = Outcome(match.MatchResult(), myTeam);
        var games = match.GameResults(myTeam);
        var duration = match.EndedAt - (match.StartedAt ?? match.FirstTime);
        return $"Match over: {result ?? "no result"} {games.Count(g => g.Result == "win")}-{games.Count(g => g.Result == "loss")}"
               + $" vs {Describe(match.Opponent(ClientId, ScreenName))}"
               + (reason is null ? "" : $" ({reason.Replace("ResultReason_", "", StringComparison.Ordinal)})")
               + (duration is { } d ? $" · {(int)d.TotalMinutes} min" : "")
               + $" · {match.Events.Count:N0} events";
    }

    /// <summary>"win", "loss" or "draw" for the player's team, with Arena's reason.</summary>
    private static (string? Result, string? Reason) Outcome(JsonElement? result, int? myTeam)
    {
        if (result is not { } r) return (null, null);
        var reason = r.GetStringOrNull("reason");
        if (r.GetStringOrNull("result") == "ResultType_Draw") return ("draw", reason);
        var winner = r.GetIntOrNull("winningTeamId");
        if (winner is null || myTeam is null) return (null, reason);
        return (winner == myTeam ? "win" : "loss", reason);
    }

    private static string Describe(JsonElement? player) => player?.GetStringOrNull("playerName") ?? "?";

    private static List<(int GrpId, int Quantity)> Group(JsonElement deck, string property)
    {
        var cards = new List<(int GrpId, int Quantity)>();
        if (!deck.TryGet(property, out var ids) || ids.ValueKind != JsonValueKind.Array) return cards;
        var index = new Dictionary<int, int>();
        foreach (var id in ids.EnumerateArray())
        {
            if (!id.TryGetInt32(out var grpId)) continue;
            if (index.TryGetValue(grpId, out var at)) cards[at] = (grpId, cards[at].Quantity + 1);
            else
            {
                index[grpId] = cards.Count;
                cards.Add((grpId, 1));
            }
        }
        return cards;
    }

    private static void WriteCards(Utf8JsonWriter writer, string name, List<(int GrpId, int Quantity)>? cards)
    {
        if (cards is null) return;
        writer.WriteStartArray(name);
        foreach (var (grpId, quantity) in cards)
        {
            writer.WriteStartObject();
            writer.WriteNumber("grpId", grpId);
            writer.WriteNumber("quantity", quantity);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static void WriteElement(Utf8JsonWriter writer, string name, JsonElement? element)
    {
        if (element is not { } value) return;
        writer.WritePropertyName(name);
        value.WriteTo(writer);
    }

    private sealed class OpenMatch
    {
        private readonly SortedDictionary<int, GameProgress> _games = [];

        public string? MatchId { get; set; }
        public string? EventId { get; set; }
        public string? Format { get; set; }
        public string? WinCondition { get; set; }
        public (string? DeckId, string? Name)? CourseDeck { get; set; }
        public JsonElement? Players { get; set; }
        public JsonElement? FinalResult { get; set; }
        public List<(int GrpId, int Quantity)>? MainDeck { get; set; }
        public List<(int GrpId, int Quantity)>? Sideboard { get; set; }
        public int? SeatId { get; set; }
        public DateTimeOffset? StartedAt { get; set; }
        public DateTimeOffset? EndedAt { get; set; }
        public DateTimeOffset? FirstTime { get; private set; }
        public DateTimeOffset? LastTime { get; private set; }
        public bool Completed { get; set; }
        public bool AnnouncedStart { get; set; }
        public int? SummaryIndex { get; set; }
        public int CurrentGame { get; set; }
        public List<byte[]> Events { get; } = [];

        public void Add(RecordedEvent e)
        {
            Events.Add(e.Json);
            FirstTime ??= e.Time;
            LastTime = e.Time ?? LastTime;
        }

        public GameProgress Game(int number)
        {
            if (!_games.TryGetValue(number, out var game)) _games[number] = game = new GameProgress();
            return game;
        }

        public JsonElement? Me(string? clientId, string? screenName)
            => FindPlayer(p => clientId is not null && p.GetStringOrNull("userId") == clientId)
               ?? FindPlayer(p => screenName is not null && p.GetStringOrNull("playerName") == screenName)
               ?? FindPlayer(p => SeatId is not null && p.GetIntOrNull("systemSeatId") == SeatId);

        public JsonElement? Opponent(string? clientId, string? screenName)
        {
            var myTeam = Me(clientId, screenName)?.GetIntOrNull("teamId");
            return myTeam is null ? null : FindPlayer(p => p.GetIntOrNull("teamId") != myTeam);
        }

        public JsonElement? MatchResult()
            => Results().Where(r => r.GetStringOrNull("scope") == "MatchScope_Match").Cast<JsonElement?>().FirstOrDefault();

        /// <summary>Per game: the final match result's game entries, in order, over what the game states said.</summary>
        public List<(int Number, DateTimeOffset? StartedAt, DateTimeOffset? EndedAt, int Turns, string? Result, string? Reason)> GameResults(int? myTeam)
        {
            var finals = Results().Where(r => r.GetStringOrNull("scope") == "MatchScope_Game").ToList();
            var count = Math.Max(finals.Count, _games.Count == 0 ? 0 : _games.Keys.Max());
            var games = new List<(int, DateTimeOffset?, DateTimeOffset?, int, string?, string?)>();
            for (var number = 1; number <= count; number++)
            {
                _games.TryGetValue(number, out var progress);
                var (result, reason) = Outcome(number <= finals.Count ? finals[number - 1] : progress?.Result, myTeam);
                games.Add((number, progress?.StartedAt, progress?.EndedAt, progress?.Turns ?? 0, result, reason));
            }
            return games;
        }

        private IEnumerable<JsonElement> Results()
            => FinalResult is { } final ? final.ArrayOrEmpty("resultList") : [];

        private JsonElement? FindPlayer(Func<JsonElement, bool> predicate)
            => Players is { ValueKind: JsonValueKind.Array } players
                ? players.EnumerateArray().Where(predicate).Cast<JsonElement?>().FirstOrDefault()
                : null;
    }

    private sealed class GameProgress
    {
        public DateTimeOffset? StartedAt { get; set; }
        public DateTimeOffset? EndedAt { get; set; }
        public int Turns { get; set; }
        public JsonElement? Result { get; set; }
    }
}
