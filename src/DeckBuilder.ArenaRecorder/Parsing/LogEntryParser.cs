using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DeckBuilder.ArenaRecorder.Parsing;

/// <summary>
/// Groups the lines of Player.log into entries. The shapes it knows (client 2026.x):
/// <code>
/// [UnityCrossThreadLogger]==> EventJoin {"id":"…","request":"{…}"}
/// [UnityCrossThreadLogger]16.09.2026 16:02:06
/// &lt;== EventJoin(…)
/// {…single-line JSON, or plain text such as Success…}
/// [UnityCrossThreadLogger]16.09.2026 16:12:05: Match to CLIENTID: GreToClientEvent
/// {…single-line JSON…}
/// [UnityCrossThreadLogger]16.09.2026 16:12:06: CLIENTID to Match: ClientToGremessage
/// {
///   …pretty-printed JSON…
/// }
/// [UnityCrossThreadLogger]STATE CHANGED {"old":"Playing","new":"MatchCompleted"}
/// [TaskLogger]Doorbell response: {…}
/// 16.09.2026 16:17:17 OnExitMatchScene
/// …any other line…
/// </code>
/// Every non-blank line ends up in some entry, so nothing Arena writes is dropped.
/// </summary>
public sealed partial class LogEntryParser(CultureInfo culture)
{
    private const string CrossThreadLogger = "UnityCrossThreadLogger";
    private const string CrossThreadPrefix = "[" + CrossThreadLogger + "]";
    private const string UnclosedJson = "The JSON payload ends before it is closed.";

    [GeneratedRegex(@"^(?<ts>.+?): Match to (?<conn>[^\s:]+): (?<msg>\S+)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex FromMatchHeader();

    [GeneratedRegex(@"^(?<ts>.+?): (?<conn>[^\s:]+) to Match: (?<msg>\S+)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex ToMatchHeader();

    [GeneratedRegex(@"^(?<ts>\d{1,4}[./-] ?\d{1,2}[./-] ?\d{1,4}\.? \d{1,2}:\d{2}:\d{2}(?: ?[AaPp]\.? ?[Mm]\.?)?):? (?<rest>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingTimestamp();

    private readonly StringBuilder _body = new();
    private LogEntry? _pending;
    private bool _inJson;
    private JsonBalance _balance;
    private LogLine? _logTimeLine;

    public void Push(in LogLine line, List<LogEntry> output)
    {
        if (_pending is not null && Continue(line, output)) return;
        Start(line, output);
    }

    /// <summary>Emits whatever is still waiting for more lines. Call at the end of a log.</summary>
    public void Flush(List<LogEntry> output)
    {
        if (_pending is not null)
        {
            if (_inJson)
            {
                _pending.Error = UnclosedJson;
                _pending.Text = _body.ToString();
            }
            Emit(output);
        }
        EmitUnusedLogTime(output);
    }

    /// <summary>Offers the line to the entry waiting for its payload; false when the line starts something new.</summary>
    private bool Continue(in LogLine line, List<LogEntry> output)
    {
        var entry = _pending!;
        var text = line.Text;
        if (_inJson)
        {
            if (IsHeader(text))
            {
                // The payload never closed; keep what there was and let the header start its own entry.
                entry.Error = UnclosedJson;
                entry.Text = _body.ToString();
                Emit(output);
                return false;
            }
            _body.Append('\n').Append(text);
            entry.LineCount++;
            entry.ObservedAt = line.ObservedAt;
            _balance.Feed(text);
            if (_balance.IsComplete || _balance.IsBroken) FinishJson(output);
            return true;
        }

        var trimmed = text.AsSpan().TrimStart();
        if (trimmed.Length > 0 && (trimmed[0] == '{' || trimmed[0] == '[' && !IsHeader(text) && !TryLogger(text, out _, out _)))
        {
            entry.LineCount++;
            entry.ObservedAt = line.ObservedAt;
            BeginJson(text, output);
            return true;
        }
        if (entry.Kind == LogEntryKind.Response && trimmed.Length > 0 && !IsHeader(text))
        {
            // Some responses are plain text, e.g. DeckDeleteDeck answers "Success".
            entry.Text = text;
            entry.LineCount++;
            entry.ObservedAt = line.ObservedAt;
            Emit(output);
            return true;
        }
        Emit(output);
        return false;
    }

    private void Start(in LogLine line, List<LogEntry> output)
    {
        var text = line.Text;
        var trimmed = text.AsSpan().TrimStart();
        if (trimmed.IsWhiteSpace()) return;

        if (text.StartsWith(CrossThreadPrefix, StringComparison.Ordinal))
        {
            StartCrossThread(line, text[CrossThreadPrefix.Length..], output);
            return;
        }

        if (text.StartsWith("<== ", StringComparison.Ordinal))
        {
            var header = text[4..].Trim();
            var open = header.IndexOf('(');
            var close = header.LastIndexOf(')');
            var response = NewEntry(LogEntryKind.Response, line, null);
            response.Method = open > 0 ? header[..open] : header;
            response.Id = open > 0 && close > open ? header[(open + 1)..close] : null;
            WaitForPayload(response);
            return;
        }

        if (text.StartsWith("==> ", StringComparison.Ordinal))
        {
            output.Add(Request(line, text[4..], null));
            return;
        }

        if (trimmed[0] == '[' && TryLogger(text, out var logger, out var afterLogger))
        {
            output.Add(Labeled(line, afterLogger, logger));
            return;
        }

        if (trimmed[0] is '{' or '[')
        {
            _pending = NewEntry(LogEntryKind.Json, line, null);
            BeginJson(text, output);
            return;
        }

        if (LeadingTimestamp().Match(text) is { Success: true } leading)
        {
            EmitUnusedLogTime(output);
            var entry = NewEntry(LogEntryKind.Text, line, null);
            entry.LogTime = leading.Groups["ts"].Value;
            entry.Text = leading.Groups["rest"].Value;
            output.Add(entry);
            return;
        }

        var plain = NewEntry(LogEntryKind.Text, line, null);
        plain.Text = text;
        output.Add(plain);
    }

    private void StartCrossThread(in LogLine line, string rest, List<LogEntry> output)
    {
        if (rest.StartsWith("==> ", StringComparison.Ordinal))
        {
            output.Add(Request(line, rest[4..], CrossThreadLogger));
            return;
        }
        if (LogTimestamps.IsTimestamp(rest, culture))
        {
            // A timestamp on its own line dates the entry that follows (a front-door response).
            EmitUnusedLogTime(output);
            _logTimeLine = line with { Text = rest };
            return;
        }
        foreach (var (pattern, kind) in MatchHeaders)
        {
            if (pattern.Match(rest) is not { Success: true } header || !LogTimestamps.IsTimestamp(header.Groups["ts"].ValueSpan, culture)) continue;
            EmitUnusedLogTime(output);
            var message = NewEntry(kind, line, CrossThreadLogger);
            message.LogTime = header.Groups["ts"].Value;
            message.Connection = header.Groups["conn"].Value;
            message.Message = header.Groups["msg"].Value;
            WaitForPayload(message);
            return;
        }
        var colon = rest.IndexOf(": ", StringComparison.Ordinal);
        if (colon > 0 && LogTimestamps.IsTimestamp(rest.AsSpan(0, colon), culture))
        {
            // "<timestamp>: <something>" in a shape not known yet; a JSON payload may follow on the next lines.
            EmitUnusedLogTime(output);
            var unknown = NewEntry(LogEntryKind.Json, line, CrossThreadLogger);
            unknown.LogTime = rest[..colon];
            unknown.Label = rest[(colon + 2)..].Trim();
            WaitForPayload(unknown);
            return;
        }
        output.Add(Labeled(line, rest, CrossThreadLogger));
    }

    private static readonly (Regex Pattern, LogEntryKind Kind)[] MatchHeaders =
    [
        (FromMatchHeader(), LogEntryKind.FromMatch),
        (ToMatchHeader(), LogEntryKind.ToMatch),
    ];

    private LogEntry Request(in LogLine line, string rest, string? logger)
    {
        var space = rest.IndexOf(' ');
        var payload = space > 0 ? rest[(space + 1)..].Trim() : "";
        var entry = NewEntry(LogEntryKind.Request, line, logger);
        entry.Method = space > 0 ? rest[..space] : rest.Trim();
        if (payload.Length > 0 && payload[0] is '{' or '[' && IsJson(payload)) entry.Json = payload;
        else if (payload.Length > 0) entry.Text = payload;
        return entry;
    }

    /// <summary>A line after its logger prefix: JSON with an optional label in front of it, or text.</summary>
    private LogEntry Labeled(in LogLine line, string rest, string? logger)
    {
        var entry = NewEntry(LogEntryKind.Text, line, logger);
        var start = rest.IndexOfAny(['{', '[']);
        var end = rest.AsSpan().TrimEnd();
        if (start >= 0 && end.Length > start && end[^1] is '}' or ']' && IsJson(rest[start..end.Length]))
        {
            entry.Kind = LogEntryKind.Json;
            entry.Json = rest[start..end.Length];
            var label = rest[..start].Trim().TrimEnd(':').TrimEnd();
            entry.Label = label.Length > 0 ? label : null;
            return entry;
        }
        entry.Text = rest;
        return entry;
    }

    private LogEntry NewEntry(LogEntryKind kind, in LogLine line, string? logger)
        => new() { Kind = kind, Line = line.Number, Offset = line.Offset, ObservedAt = line.ObservedAt, Logger = logger, LogTime = TakeLogTime() };

    private void WaitForPayload(LogEntry entry)
    {
        _pending = entry;
        _inJson = false;
    }

    private void BeginJson(string text, List<LogEntry> output)
    {
        _inJson = true;
        _balance = default;
        _body.Clear().Append(text);
        _balance.Feed(text);
        if (_balance.IsComplete || _balance.IsBroken) FinishJson(output);
    }

    private void FinishJson(List<LogEntry> output)
    {
        _pending!.Json = _body.ToString();
        Emit(output);
    }

    private void Emit(List<LogEntry> output)
    {
        var entry = _pending!;
        if (entry is { Kind: LogEntryKind.Json, Json: null, Text: null })
        {
            // A "<timestamp>: <text>" header that got no payload after all.
            entry.Kind = LogEntryKind.Text;
            entry.Text = entry.Label;
            entry.Label = null;
        }
        output.Add(entry);
        _pending = null;
        _inJson = false;
        _body.Clear();
    }

    private string? TakeLogTime()
    {
        var value = _logTimeLine?.Text;
        _logTimeLine = null;
        return value;
    }

    /// <summary>A timestamp line that no entry followed is kept as an entry of its own.</summary>
    private void EmitUnusedLogTime(List<LogEntry> output)
    {
        if (_logTimeLine is not { } line) return;
        _logTimeLine = null;
        output.Add(new LogEntry { Kind = LogEntryKind.Text, Line = line.Number, Offset = line.Offset, ObservedAt = line.ObservedAt, Logger = CrossThreadLogger, LogTime = line.Text });
    }

    /// <summary>Lines that always start a new entry, even in the middle of a payload.</summary>
    private static bool IsHeader(string text)
        => text.StartsWith(CrossThreadPrefix, StringComparison.Ordinal)
           || text.StartsWith("<== ", StringComparison.Ordinal)
           || text.StartsWith("==> ", StringComparison.Ordinal);

    /// <summary>A "[Name]" prefix such as [TaskLogger] or [D3D12 Device Filter], but not a JSON array.</summary>
    private static bool TryLogger(string text, out string logger, out string rest)
    {
        logger = rest = "";
        var close = text.IndexOf(']');
        if (!text.StartsWith('[') || close is < 2 or > 64) return false;
        var name = text.AsSpan(1, close - 1);
        if (name.ContainsAny('"', '[', '{') || !name.ContainsAnyInRange('A', 'Z') && !name.ContainsAnyInRange('a', 'z')) return false;
        logger = name.ToString();
        rest = text[(close + 1)..].TrimStart();
        return true;
    }

    private static bool IsJson(string text)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(text), new JsonReaderOptions { MaxDepth = 256 });
        try
        {
            while (reader.Read()) { }
            return reader.BytesConsumed > 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
