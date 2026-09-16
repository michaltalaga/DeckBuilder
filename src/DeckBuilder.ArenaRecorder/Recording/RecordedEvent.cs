using System.Globalization;
using System.Text.Json;
using DeckBuilder.ArenaRecorder.Parsing;

namespace DeckBuilder.ArenaRecorder.Recording;

/// <summary>A log entry as recorded: numbered, dated, with its payload parsed and its JSON line ready.</summary>
public sealed class RecordedEvent : IDisposable
{
    public required long Seq { get; init; }

    public required LogEntry Entry { get; init; }

    /// <summary>Best known UTC time of the entry; see <see cref="TimeSource"/>.</summary>
    public DateTimeOffset? Time { get; init; }

    /// <summary>
    /// Where <see cref="Time"/> comes from: <c>payload</c> (the match message's own timestamp, ms precision),
    /// <c>log</c> (the log header, second precision), <c>observed</c> (when the recorder read the line live)
    /// or <c>inherited</c> (the last known time before the entry, for lines Arena writes without one).
    /// </summary>
    public string? TimeSource { get; init; }

    /// <summary>Request id, from the log line or the request envelope.</summary>
    public string? Id { get; init; }

    /// <summary>Text of the line, or a payload that is not JSON.</summary>
    public string? Text { get; init; }

    /// <summary>The parsed payload; for requests, the request itself without its envelope.</summary>
    public JsonDocument? Payload { get; init; }

    public string? Error { get; init; }

    /// <summary>The event as one compact JSON object, as written to events.jsonl.</summary>
    public byte[] Json { get; set; } = [];

    public LogEntryKind Kind => Entry.Kind;

    /// <summary>Read while the recorder was following the log, as opposed to catching up on older lines.</summary>
    public bool IsLive => Entry.ObservedAt is not null;

    /// <summary>The payload root, or an undefined element when there is none.</summary>
    public JsonElement Data => Payload?.RootElement ?? default;

    public bool Is(LogEntryKind kind, string methodOrMessage)
        => Kind == kind && string.Equals(kind is LogEntryKind.FromMatch or LogEntryKind.ToMatch ? Entry.Message : Entry.Method, methodOrMessage, StringComparison.Ordinal);

    public void Dispose() => Payload?.Dispose();
}

/// <summary>Numbers entries, parses their payloads, dates them and serializes them.</summary>
public sealed class EventFactory(CultureInfo culture, TimeZoneInfo zone, DateTimeOffset? startTime)
{
    private long _seq;
    private DateTimeOffset? _lastTime = startTime;
    private string? _cachedLogTime;
    private DateTimeOffset? _cachedLogTimeValue;

    public long Count => _seq;

    public RecordedEvent Create(LogEntry entry)
    {
        JsonDocument? payload = null;
        var error = entry.Error;
        var text = entry.Text;
        var id = entry.Id;
        if (entry.Json is not null)
        {
            try
            {
                payload = JsonDocument.Parse(entry.Json, JsonFiles.DocumentOptions);
            }
            catch (JsonException e)
            {
                error ??= e.Message;
                text ??= entry.Json;
            }
        }
        if (entry.Kind == LogEntryKind.Request && payload is not null) payload = UnwrapRequest(payload, ref id, ref text);

        var (time, source) = ResolveTime(entry, payload);
        var recorded = new RecordedEvent { Seq = ++_seq, Entry = entry, Time = time, TimeSource = source, Id = id, Text = text, Payload = payload, Error = error };
        recorded.Json = JsonFiles.ToBytes(writer => Write(writer, recorded));
        return recorded;
    }

    /// <summary>Requests are logged as {"id":"…","request":"&lt;JSON as a string&gt;"}; the event keeps the request itself.</summary>
    private static JsonDocument? UnwrapRequest(JsonDocument envelope, ref string? id, ref string? text)
    {
        var root = envelope.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("request", out var request)) return envelope;
        if (root.TryGetProperty("id", out var idElement) && idElement.ValueKind == JsonValueKind.String) id ??= idElement.GetString();

        JsonDocument? inner = null;
        if (request.ValueKind == JsonValueKind.String)
        {
            var value = request.GetString()!;
            // Some requests are encoded twice ("\"{}\""): unwrap until the value is not a string holding JSON.
            for (var depth = 0; depth < 3 && inner is null; depth++)
            {
                var trimmed = value.AsSpan().Trim();
                if (trimmed.Length == 0 || trimmed[0] is not ('{' or '[' or '"')) break;
                try
                {
                    var parsed = JsonDocument.Parse(value, JsonFiles.DocumentOptions);
                    if (parsed.RootElement.ValueKind == JsonValueKind.String)
                    {
                        value = parsed.RootElement.GetString()!;
                        parsed.Dispose();
                        continue;
                    }
                    inner = parsed;
                }
                catch (JsonException)
                {
                    break;
                }
            }
            if (inner is null) text ??= value;
        }
        else
        {
            inner = JsonDocument.Parse(request.GetRawText(), JsonFiles.DocumentOptions);
        }
        envelope.Dispose();
        return inner;
    }

    private (DateTimeOffset? Time, string? Source) ResolveTime(LogEntry entry, JsonDocument? payload)
    {
        (DateTimeOffset?, string?) result = (null, null);
        if (entry.Kind is LogEntryKind.FromMatch or LogEntryKind.ToMatch
            && payload?.RootElement is { ValueKind: JsonValueKind.Object } root
            && root.TryGetProperty("timestamp", out var timestamp)
            && LogTimestamps.FromPayload(timestamp) is { } payloadTime)
            result = (payloadTime, "payload");
        else if (ParseLogTime(entry.LogTime) is { } logTime)
            result = (logTime, "log");
        else if (entry.ObservedAt is { } observed)
            result = (observed, "observed");
        else if (_lastTime is { } last)
            result = (last, "inherited");
        if (result.Item1 is not null) _lastTime = result.Item1;
        return result;
    }

    private DateTimeOffset? ParseLogTime(string? text)
    {
        if (text is null) return null;
        if (!string.Equals(text, _cachedLogTime, StringComparison.Ordinal))
        {
            _cachedLogTime = text;
            _cachedLogTimeValue = LogTimestamps.ParseUtc(text, culture, zone);
        }
        return _cachedLogTimeValue;
    }

    private static void Write(Utf8JsonWriter writer, RecordedEvent e)
    {
        var entry = e.Entry;
        writer.WriteStartObject();
        writer.WriteNumber("seq", e.Seq);
        writer.WriteTime("time", e.Time);
        writer.WriteOptional("timeSource", e.TimeSource);
        writer.WriteTime("observedAt", entry.ObservedAt);
        writer.WriteString("kind", KindName(entry.Kind));
        writer.WriteOptional("logger", entry.Logger);
        writer.WriteOptional("logTime", entry.LogTime);
        writer.WriteOptional("label", entry.Label);
        writer.WriteOptional("method", entry.Method);
        writer.WriteOptional("id", e.Id);
        writer.WriteOptional("connection", entry.Connection);
        writer.WriteOptional("message", entry.Message);
        writer.WriteOptional("text", e.Text);
        if (e.Payload is not null)
        {
            writer.WritePropertyName("data");
            e.Payload.RootElement.WriteTo(writer);
        }
        writer.WriteOptional("error", e.Error);
        writer.WriteNumber("line", entry.Line);
        if (entry.LineCount > 1) writer.WriteNumber("lines", entry.LineCount);
        writer.WriteNumber("offset", entry.Offset);
        writer.WriteEndObject();
    }

    public static string KindName(LogEntryKind kind) => kind switch
    {
        LogEntryKind.Text => "text",
        LogEntryKind.Json => "json",
        LogEntryKind.Request => "request",
        LogEntryKind.Response => "response",
        LogEntryKind.FromMatch => "fromMatch",
        LogEntryKind.ToMatch => "toMatch",
        _ => kind.ToString(),
    };
}
