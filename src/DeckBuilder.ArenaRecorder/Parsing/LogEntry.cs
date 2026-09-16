namespace DeckBuilder.ArenaRecorder.Parsing;

/// <summary>What a log entry is. The names are written to the recorded files in camelCase.</summary>
public enum LogEntryKind
{
    /// <summary>A plain line: Unity engine output, client diagnostics, anything without a payload.</summary>
    Text,

    /// <summary>A line (or pretty-printed block) with a JSON payload, e.g. <c>STATE CHANGED {...}</c>.</summary>
    Json,

    /// <summary>A call from the client to the Arena front door: <c>==> Method {"id":…,"request":"…"}</c>.</summary>
    Request,

    /// <summary>The front door's answer: <c>&lt;== Method(id)</c> followed by the payload.</summary>
    Response,

    /// <summary>A message from the match server (game rules engine, match room) to the client.</summary>
    FromMatch,

    /// <summary>A message from the client to the match server: the player's decisions and UI events.</summary>
    ToMatch,
}

/// <summary>One logical entry of Player.log: a header line plus its payload lines, if any.</summary>
public sealed class LogEntry
{
    public required LogEntryKind Kind { get; set; }

    /// <summary>1-based number of the first line.</summary>
    public required long Line { get; init; }

    /// <summary>Byte offset of the first line in the log.</summary>
    public required long Offset { get; init; }

    /// <summary>How many log lines the entry spans.</summary>
    public int LineCount { get; set; } = 1;

    /// <summary>When the recorder read the entry's last line, for live reads only.</summary>
    public DateTimeOffset? ObservedAt { get; set; }

    /// <summary>The bracketed logger prefix, e.g. <c>UnityCrossThreadLogger</c>.</summary>
    public string? Logger { get; set; }

    /// <summary>The timestamp exactly as the log wrote it (local time, culture format).</summary>
    public string? LogTime { get; set; }

    /// <summary>The text in front of a JSON payload, e.g. <c>STATE CHANGED</c>.</summary>
    public string? Label { get; set; }

    /// <summary>Front-door method name of a request or response.</summary>
    public string? Method { get; set; }

    /// <summary>Request id pairing a request with its response.</summary>
    public string? Id { get; set; }

    /// <summary>Match server connection (the player's client id) of a match message.</summary>
    public string? Connection { get; set; }

    /// <summary>Match message name, e.g. <c>GreToClientEvent</c>.</summary>
    public string? Message { get; set; }

    /// <summary>Line text, or a payload that is not JSON.</summary>
    public string? Text { get; set; }

    /// <summary>The JSON payload as written.</summary>
    public string? Json { get; set; }

    /// <summary>Set when the payload could not be read.</summary>
    public string? Error { get; set; }
}
