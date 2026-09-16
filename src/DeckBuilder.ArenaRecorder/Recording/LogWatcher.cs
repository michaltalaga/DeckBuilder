using System.Globalization;
using System.Text.Json;

namespace DeckBuilder.ArenaRecorder.Recording;

/// <summary>
/// Follows Player.log. Arena rewrites the file at every start, renaming the previous one to
/// Player-prev.log, so the watcher: records Player-prev.log first if it holds a session not
/// fully recorded yet; catches up on the current log (resuming its archived session if there is
/// one); then reads whatever Arena appends, polling. When the log turns out to be a new one, the
/// rest of the old session is read from Player-prev.log before the new session starts.
/// </summary>
public sealed class LogWatcher(RecorderContext context, string logPath) : IDisposable
{
    private const int ChunkSize = 1024 * 1024;

    private readonly string _previousPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(logPath))!, "Player-prev.log");
    private readonly byte[] _buffer = new byte[ChunkSize];
    private SessionRecorder? _session;
    private bool _following;
    private bool _waitingReported;
    private bool _detailedLogsWarned;
    private (long Length, byte[] Head)? _exited;

    public SessionRecorder? Session => _session;

    /// <summary>Records Player-prev.log if needed and catches up on Player.log.</summary>
    public void Start()
    {
        if (File.Exists(_previousPath))
        {
            try
            {
                RecordFile(context, _previousPath);
            }
            catch (IOException e)
            {
                context.Reporter.Warning($"Could not read {_previousPath}: {e.Message}");
            }
        }
        Poll();
        _following = true;
        context.Reporter.Info($"Watching {logPath} for new lines; press Ctrl+C to stop.");
    }

    /// <summary>Reads what Arena wrote since the last poll. Returns whether anything was read.</summary>
    public bool Poll()
    {
        FileStream stream;
        try
        {
            stream = OpenShared(logPath);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            if (!_waitingReported) context.Reporter.Info($"Waiting for {logPath} (start MTG Arena).");
            _waitingReported = true;
            return false;
        }
        catch (IOException)
        {
            return false;
        }

        using (stream)
        {
            _waitingReported = false;
            if (_session is not null && !IsSameLog(stream, _session.ArchivedBytes, _session.Head))
            {
                FinishFromPrevious(_session);
                CloseSession(ended: true);
            }

            bool read;
            if (_session is null)
            {
                // After Arena quits its log stays as it is until the next start; nothing to reopen.
                if (_exited is { } exited && stream.Length == exited.Length && IsSameLog(stream, exited.Length, exited.Head)) return false;
                var identity = Identify(stream, complete: false);
                if (identity is null) return false;
                _session = OpenSession(context, identity, stream, logPath, skipIfRecorded: true);
                if (_session is null)
                {
                    context.Reporter.Info($"Session {identity.Id}: {Path.GetFileName(logPath)} is already recorded; waiting for Arena to write more.");
                    _exited = (stream.Length, ReadHead(stream));
                    return false;
                }
                _exited = null;
                _detailedLogsWarned = false;
                var resumed = _session.ArchivedBytes > 0;
                read = Copy(stream, _session, _following ? context.Clock.GetUtcNow() : null);
                if (!_following || resumed)
                {
                    context.Reporter.Info($"Session {_session.Identity.Id}: {(resumed ? "resumed" : "recording")} {logPath}, "
                                          + $"{Megabytes(_session.ArchivedBytes)}, {_session.Matches.Count} matches so far.");
                }
                else
                {
                    context.Reporter.Happened(context.Clock.GetUtcNow(), $"Arena started: new session {_session.Identity.Id}");
                }
            }
            else
            {
                read = Copy(stream, _session, context.Clock.GetUtcNow());
            }

            WarnIfDetailedLogsOff();
            if (_session.ArenaExited)
            {
                _exited = (_session.ArchivedBytes, _session.Head.ToArray());
                CloseSession(ended: true);
            }
            return read;
        }
    }

    private void WarnIfDetailedLogsOff()
    {
        if (_detailedLogsWarned || _session?.DetailedLogs != false) return;
        _detailedLogsWarned = true;
        context.Reporter.Warning("Arena's detailed logs are off, so games and inventory are not in the log. "
                                 + "Turn on Options > Account > Detailed Logs (Plugin Support) and restart Arena.");
    }

    /// <summary>Closes the session being followed without marking it ended (Arena may still be running).</summary>
    public void Stop()
    {
        if (_session is null) return;
        Poll();
        if (_session is not null) CloseSession(ended: false);
    }

    public void Dispose() => _session?.Dispose();

    /// <summary>
    /// Records a whole log file that Arena is done with (Player-prev.log, an old copy): skips it when
    /// its session is already fully recorded, otherwise records what is missing and ends the session.
    /// Returns whether anything was recorded.
    /// </summary>
    public static bool RecordFile(RecorderContext context, string path)
    {
        using var stream = OpenShared(path);
        var identity = Identify(stream, complete: true, context);
        if (identity is null)
        {
            context.Reporter.Warning($"{path} is empty.");
            return false;
        }
        using var session = OpenSession(context, identity, stream, Path.GetFullPath(path), skipIfRecorded: true);
        if (session is null)
        {
            context.Reporter.Info($"Session {identity.Id}: {Path.GetFileName(path)} is already recorded.");
            return false;
        }
        CopyAll(stream, session, null, new byte[ChunkSize]);
        session.Close(ended: true);
        context.Reporter.Info($"Session {session.Identity.Id}: recorded {Path.GetFileName(path)}, "
                              + $"{Megabytes(session.ArchivedBytes)}, {session.Lines:N0} lines, {session.Events:N0} events, {session.Matches.Count} matches.");
        return true;
    }

    private SessionIdentity? Identify(FileStream stream, bool complete) => Identify(stream, complete, context);

    private static SessionIdentity? Identify(FileStream stream, bool complete, RecorderContext context)
    {
        var head = new byte[(int)Math.Min(stream.Length, SessionIdentifier.HeadSize)];
        stream.Position = 0;
        var read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        return SessionIdentifier.Identify(head.AsSpan(0, read), complete, context.Culture, context.Zone);
    }

    /// <summary>
    /// Opens the session a log belongs to. An archive under the same name that is not a prefix of
    /// this log belongs to another log, so the session gets a numbered name instead of touching it.
    /// </summary>
    private static SessionRecorder? OpenSession(RecorderContext context, SessionIdentity identity, FileStream log, string source, bool skipIfRecorded = false)
    {
        var id = identity.Id;
        for (var attempt = 2; ; attempt++)
        {
            var archived = Path.Combine(context.Store.SessionDirectory(id), RawArchive.LogFileName);
            if (!File.Exists(archived)) break;
            using (var existing = OpenShared(archived))
            {
                if (existing.Length == 0) break;
                if (existing.Length <= log.Length && CommonPrefixLength(existing, log) == existing.Length)
                {
                    if (skipIfRecorded && existing.Length == log.Length && IsEnded(context.Store.SessionDirectory(id))) return null;
                    break;
                }
            }
            id = string.Create(CultureInfo.InvariantCulture, $"{identity.Id}_{attempt}");
        }
        return SessionRecorder.Open(context, identity with { Id = id }, source);
    }

    private static bool IsEnded(string sessionDirectory)
    {
        var path = Path.Combine(sessionDirectory, "session.json");
        if (!File.Exists(path)) return false;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            return doc.RootElement.TryGet("ended", out var ended) && ended.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static byte[] ReadHead(FileStream stream)
    {
        var head = new byte[(int)Math.Min(stream.Length, RawArchive.HeadSize)];
        stream.Position = 0;
        return head[..stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false)];
    }

    /// <summary>Whether the file still starts with the archived head and has not shrunk below what was archived.</summary>
    private bool IsSameLog(FileStream stream, long archivedBytes, ReadOnlySpan<byte> head)
    {
        if (stream.Length < archivedBytes) return false;
        var count = (int)Math.Min(head.Length, stream.Length);
        stream.Position = 0;
        var read = stream.ReadAtLeast(_buffer.AsSpan(0, count), count, throwOnEndOfStream: false);
        return read == count && _buffer.AsSpan(0, count).SequenceEqual(head[..count]);
    }

    /// <summary>Arena renamed the log before the watcher read its end: take the rest from Player-prev.log.</summary>
    private void FinishFromPrevious(SessionRecorder session)
    {
        try
        {
            using var previous = OpenShared(_previousPath);
            if (previous.Length > session.ArchivedBytes && IsSameLog(previous, session.ArchivedBytes, session.Head)) Copy(previous, session, null);
        }
        catch (IOException)
        {
            // No Player-prev.log (or it is locked): the session ends with what was read.
        }
    }

    private void CloseSession(bool ended)
    {
        var session = _session!;
        _session = null;
        var exited = session.ArenaExited;
        session.Close(ended);
        context.Reporter.Happened(context.Clock.GetUtcNow(), $"{(exited ? "Arena closed: session" : "Session")} {session.Identity.Id} {(ended ? "ended" : "saved")}, "
                                                             + $"{Megabytes(session.ArchivedBytes)}, {session.Events:N0} events, {session.Matches.Count} matches.");
    }

    private bool Copy(FileStream stream, SessionRecorder session, DateTimeOffset? observedAt)
        => CopyAll(stream, session, observedAt, _buffer);

    private static bool CopyAll(FileStream stream, SessionRecorder session, DateTimeOffset? observedAt, byte[] buffer)
    {
        var position = session.ArchivedBytes;
        var length = stream.Length;
        if (length <= position) return false;
        stream.Position = position;
        while (position < length)
        {
            var read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, length - position));
            if (read == 0) break;
            session.Append(buffer.AsSpan(0, read), observedAt);
            position += read;
        }
        session.Flush();
        return true;
    }

    private static long CommonPrefixLength(Stream a, Stream b)
    {
        a.Position = 0;
        b.Position = 0;
        var bufferA = new byte[ChunkSize];
        var bufferB = new byte[ChunkSize];
        long same = 0;
        while (true)
        {
            var readA = a.ReadAtLeast(bufferA, bufferA.Length, throwOnEndOfStream: false);
            var readB = b.ReadAtLeast(bufferB, bufferB.Length, throwOnEndOfStream: false);
            var count = Math.Min(readA, readB);
            var common = bufferA.AsSpan(0, count).CommonPrefixLength(bufferB.AsSpan(0, count));
            same += common;
            if (common < count || count < ChunkSize) return same;
        }
    }

    /// <summary>Opens a file Arena may be writing, renaming or deleting at the same time.</summary>
    private static FileStream OpenShared(string path)
        => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);

    private static string Megabytes(long bytes) => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024d / 1024d:0.0} MB");
}
