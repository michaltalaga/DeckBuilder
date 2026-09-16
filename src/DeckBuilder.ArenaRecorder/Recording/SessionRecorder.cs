using System.Globalization;
using System.Text.Json;
using DeckBuilder.ArenaRecorder.Parsing;

namespace DeckBuilder.ArenaRecorder.Recording;

/// <summary>
/// Records one Arena session (one Player.log): archives the raw bytes and derives events.jsonl,
/// match files, inventory, decks and session.json from them. Opening a session that already has
/// an archive rebuilds every derived file from the archive first, so a restarted recorder never
/// duplicates or loses anything and a better parser can re-derive old sessions.
/// </summary>
public sealed class SessionRecorder : IDisposable
{
    private const string EventsFileName = "events.jsonl";
    private const string SessionFileName = "session.json";

    private readonly RecorderContext _context;
    private readonly RawArchive _archive;
    private readonly List<LogEntry> _entries = [];
    private readonly Action<LogLine> _onLine;
    private Derivation _derived = null!;
    private int _matchVersionInSessionFile = -1;
    private bool _closed;
    private long _closedLength;

    private SessionRecorder(RecorderContext context, SessionIdentity identity, string? source)
    {
        _context = context;
        Identity = identity;
        Directory = context.Store.SessionDirectory(identity.Id);
        _archive = new RawArchive(Directory);
        var previous = ReadSessionFile(Path.Combine(Directory, SessionFileName));
        Source = source ?? previous.Source;
        WasEnded = previous.Ended;
        _onLine = line => _derived.Parser.Push(line, _entries);
    }

    public SessionIdentity Identity { get; }

    public string Directory { get; }

    /// <summary>The log file the session was recorded from.</summary>
    public string? Source { get; }

    /// <summary>Whether session.json said the session had ended when it was opened.</summary>
    public bool WasEnded { get; }

    public long ArchivedBytes => _closed ? _closedLength : _archive.Length;

    /// <summary>First bytes of the archived log, to tell whether a Player.log is still this session.</summary>
    public ReadOnlySpan<byte> Head => _archive.Head;

    public long Lines => _derived.Splitter.Lines;

    public long Events => _derived.Factory.Count;

    public IReadOnlyList<MatchSummary> Matches => _derived.Matches.Matches;

    /// <summary>What the log's "DETAILED LOGS:" line said; Arena only logs games and inventory when it is enabled.</summary>
    public bool? DetailedLogs => _derived.DetailedLogs;

    /// <summary>The log ends with Arena's shutdown; nothing more will be written to it.</summary>
    public bool ArenaExited => _derived.ArenaExited;

    /// <summary>Opens a session, creating it or rebuilding its derived files from what is already archived.</summary>
    public static SessionRecorder Open(RecorderContext context, SessionIdentity identity, string? source)
    {
        var recorder = new SessionRecorder(context, identity, source);
        recorder.Rebuild();
        return recorder;
    }

    /// <summary>Archives new bytes of the log and records what they contain.</summary>
    /// <param name="observedAt">When the bytes were read, if they were read live; null when catching up on older content.</param>
    public void Append(ReadOnlySpan<byte> bytes, DateTimeOffset? observedAt)
    {
        _archive.Append(bytes, observedAt);
        Process(bytes, observedAt);
    }

    /// <summary>Puts everything recorded so far on disk.</summary>
    public void Flush()
    {
        _archive.Flush();
        _derived.Events.Flush();
        _derived.Account.Flush();
        _context.Latest.Flush();
        if (_matchVersionInSessionFile != _derived.Matches.Version) WriteSessionFile(ended: false);
    }

    /// <summary>
    /// Records the rest of the log (a last line without a line break, an open match) and writes
    /// session.json. <paramref name="ended"/> says Arena has finished writing this log.
    /// </summary>
    public void Close(bool ended)
    {
        if (_closed) return;
        _derived.Splitter.Flush(null, _onLine);
        _derived.Parser.Flush(_entries);
        Drain();
        _derived.Matches.Close();
        _archive.Flush();
        _derived.Events.Flush();
        _derived.Account.Flush();
        _context.Latest.Flush();
        WriteSessionFile(ended);
        Dispose();
    }

    public void Dispose()
    {
        if (_closed) return;
        _closedLength = _archive.Length;
        _closed = true;
        _derived.Dispose();
        _archive.Dispose();
    }

    private void Rebuild()
    {
        foreach (var derivedFile in new[] { "decks.json", EventsFileName, "inventory.jsonl" })
            File.Delete(Path.Combine(Directory, derivedFile));
        var matches = Path.Combine(Directory, "matches");
        if (System.IO.Directory.Exists(matches)) System.IO.Directory.Delete(matches, recursive: true);

        _derived = new Derivation(_context, Identity, Directory);
        _derived.Reporter.Muted = true;
        _archive.Replay(Process);
        _derived.Reporter.Muted = false;
        _derived.Events.Flush();
        _derived.Account.Flush();
        _context.Latest.Flush();
        WriteSessionFile(ended: WasEnded);
    }

    private void Process(ReadOnlySpan<byte> bytes, DateTimeOffset? observedAt)
    {
        _derived.Splitter.Feed(bytes, observedAt, _onLine);
        Drain();
    }

    private void Drain()
    {
        foreach (var entry in _entries)
        {
            using var recorded = _derived.Factory.Create(entry);
            _derived.Events.Write(recorded.Json);
            _derived.Observe(recorded);
            _derived.Matches.Observe(recorded);
            _derived.Account.Observe(recorded);
        }
        _entries.Clear();
    }

    private void WriteSessionFile(bool ended)
    {
        var derived = _derived;
        JsonFiles.WriteAtomically(Path.Combine(Directory, SessionFileName), writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("schema", 1);
            writer.WriteString("id", Identity.Id);
            writer.WriteOptional("source", Source);
            writer.WriteTime("startedAt", Identity.StartedAt);
            writer.WriteBoolean("ended", ended);
            writer.WriteOptional("clientVersion", derived.ClientVersion);
            if (derived.DetailedLogs is { } detailed) writer.WriteBoolean("detailedLogs", detailed);
            if (derived.Matches.ClientId is not null || derived.Matches.ScreenName is not null)
            {
                writer.WriteStartObject("account");
                writer.WriteOptional("clientId", derived.Matches.ClientId);
                writer.WriteOptional("screenName", derived.Matches.ScreenName);
                writer.WriteEndObject();
            }
            writer.WriteTime("firstTime", derived.FirstTime);
            writer.WriteTime("lastTime", derived.LastTime);
            writer.WriteNumber("bytes", _archive.Length);
            writer.WriteNumber("lines", derived.Splitter.Lines);
            writer.WriteNumber("events", derived.Factory.Count);
            writer.WriteStartObject("eventKinds");
            foreach (var (kind, count) in derived.Kinds) writer.WriteNumber(EventFactory.KindName(kind), count);
            writer.WriteEndObject();
            writer.WriteNumber("inventoryRecords", derived.Account.InventoryRecords);
            writer.WriteNumber("decks", derived.Account.DeckCount);
            writer.WriteStartArray("matches");
            foreach (var match in derived.Matches.Matches)
            {
                writer.WriteStartObject();
                writer.WriteString("matchId", match.MatchId);
                writer.WriteString("file", match.File);
                writer.WriteTime("startedAt", match.StartedAt);
                writer.WriteTime("endedAt", match.EndedAt);
                writer.WriteOptional("eventId", match.EventId);
                writer.WriteOptional("opponent", match.Opponent);
                writer.WriteOptional("result", match.Result);
                writer.WriteNumber("gamesWon", match.GamesWon);
                writer.WriteNumber("gamesLost", match.GamesLost);
                writer.WriteBoolean("complete", match.Complete);
                writer.WriteNumber("events", match.Events);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        });
        _matchVersionInSessionFile = derived.Matches.Version;
    }

    private static (string? Source, bool Ended) ReadSessionFile(string path)
    {
        if (!File.Exists(path)) return (null, false);
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = doc.RootElement;
            return (root.GetStringOrNull("source"), root.TryGet("ended", out var ended) && ended.ValueKind == JsonValueKind.True);
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            return (null, false);
        }
    }

    /// <summary>Everything derived from the archive; thrown away and recreated by a rebuild.</summary>
    private sealed class Derivation : IDisposable
    {
        public Derivation(RecorderContext context, SessionIdentity identity, string directory)
        {
            Reporter = new MutableReporter(context.Reporter);
            Parser = new LogEntryParser(context.Culture);
            Factory = new EventFactory(context.Culture, context.Zone, identity.StartedAt);
            Events = new JsonLinesWriter(Path.Combine(directory, EventsFileName), append: false);
            Matches = new MatchTracker(identity.Id, directory, context.Zone, Reporter);
            Account = new AccountTracker(identity.Id, directory, context.Latest, Reporter);
        }

        public MutableReporter Reporter { get; }
        public LineSplitter Splitter { get; } = new();
        public LogEntryParser Parser { get; }
        public EventFactory Factory { get; }
        public JsonLinesWriter Events { get; }
        public MatchTracker Matches { get; }
        public AccountTracker Account { get; }
        public SortedDictionary<LogEntryKind, long> Kinds { get; } = [];
        public string? ClientVersion { get; private set; }
        public bool? DetailedLogs { get; private set; }
        public bool ArenaExited { get; private set; }
        public DateTimeOffset? FirstTime { get; private set; }
        public DateTimeOffset? LastTime { get; private set; }

        public void Observe(RecordedEvent e)
        {
            Kinds[e.Kind] = Kinds.GetValueOrDefault(e.Kind) + 1;
            FirstTime ??= e.Time;
            LastTime = e.Time ?? LastTime;
            ArenaExited = false;
            if (e is not { Kind: LogEntryKind.Text, Text: { } text } || e.Entry.Logger is not null) return;
            if (ClientVersion is null && text.StartsWith("Version: ", StringComparison.Ordinal))
                ClientVersion = text["Version: ".Length..].Trim().TrimEnd('/').Trim();
            else if (text.StartsWith("DETAILED LOGS: ", StringComparison.Ordinal))
                DetailedLogs = string.Equals(text["DETAILED LOGS: ".Length..].Trim(), "ENABLED", StringComparison.OrdinalIgnoreCase);
            else if (text == "Input System module state changed to: Shutdown.")
                ArenaExited = true; // the last line Unity writes when Arena quits
        }

        public void Dispose()
        {
            Events.Dispose();
            Account.Dispose();
        }
    }
}
