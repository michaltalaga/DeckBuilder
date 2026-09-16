using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DeckBuilder.ArenaRecorder.Parsing;

namespace DeckBuilder.ArenaRecorder.Recording;

/// <summary>
/// Layout of the recorded data:
/// <code>
/// &lt;root&gt;/sessions/&lt;yyyy-MM-dd_HH-mm-ss&gt;/   one Arena run (one Player.log)
///     Player.log, reads.jsonl                  the archived log and when it was read (source of truth)
///     events.jsonl                             every log entry as JSON, in order, dated
///     matches/&lt;start&gt;_&lt;matchId&gt;.json        one match: players, deck, games, results, every message
///     inventory.jsonl                          every inventory snapshot and change
///     decks.json                               the decks as of the end of the session
///     session.json                             summary of the session
/// &lt;root&gt;/latest/                              newest inventory, decks, rank and event courses
/// </code>
/// </summary>
public sealed class DataStore(string root)
{
    public string Root { get; } = Path.GetFullPath(root);

    public string SessionsDirectory => Path.Combine(Root, "sessions");

    public string LatestDirectory => Path.Combine(Root, "latest");

    public string SessionDirectory(string id) => Path.Combine(SessionsDirectory, id);

    public IReadOnlyList<string> SessionIds()
        => Directory.Exists(SessionsDirectory)
            ? Directory.GetDirectories(SessionsDirectory).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal).ToList()
            : [];

    /// <summary>Held while recording so two recorders never write the same files.</summary>
    public FileStream AcquireLock()
    {
        Directory.CreateDirectory(Root);
        try
        {
            return new FileStream(Path.Combine(Root, "recorder.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (IOException e)
        {
            throw new InvalidOperationException($"Another arena-recorder is already writing to {Root}.", e);
        }
    }

    public static string DefaultRoot()
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeckBuilder", "ArenaRecorder");
}

/// <summary>A session is named after the moment Arena started, as its log says.</summary>
public sealed record SessionIdentity(string Id, DateTimeOffset? StartedAt);

public static class SessionIdentifier
{
    /// <summary>How much of a log is read to find its start line.</summary>
    public const int HeadSize = 1024 * 1024;

    private const string StartupPrefix = "Startup Timestamp:";

    /// <summary>
    /// Finds the "Startup Timestamp:" line Arena writes a few KB into every log. Returns null while
    /// the log is too short to tell, unless <paramref name="complete"/> says no more is coming,
    /// in which case it falls back to the first timestamp, then to a hash of the head.
    /// </summary>
    public static SessionIdentity? Identify(ReadOnlySpan<byte> head, bool complete, CultureInfo culture, TimeZoneInfo zone)
    {
        complete |= head.Length >= HeadSize;
        var text = Encoding.UTF8.GetString(head);
        var end = complete ? text.Length : text.LastIndexOf('\n') + 1;
        var lines = text[..end].Split('\n');

        foreach (var raw in lines)
        {
            var line = raw.TrimEnd('\r');
            if (!line.StartsWith(StartupPrefix, StringComparison.Ordinal)) continue;
            if (LogTimestamps.ParseLocal(line[StartupPrefix.Length..], culture) is { } started)
                return new SessionIdentity(Name(started), LogTimestamps.ToUtc(started, zone));
        }
        if (!complete) return null;

        foreach (var raw in lines)
        {
            var line = raw.TrimEnd('\r');
            const string prefix = "[UnityCrossThreadLogger]";
            if (!line.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var rest = line[prefix.Length..];
            var colon = rest.IndexOf(": ", StringComparison.Ordinal);
            var candidate = colon > 0 ? rest[..colon] : rest;
            if (LogTimestamps.IsTimestamp(candidate, culture) && LogTimestamps.ParseLocal(candidate, culture) is { } first)
                return new SessionIdentity(Name(first), LogTimestamps.ToUtc(first, zone));
        }
        return head.Length == 0 ? null : new SessionIdentity("log-" + Convert.ToHexStringLower(SHA256.HashData(head))[..12], null);
    }

    /// <summary>The identity of a recorded session: its folder name, and the start time its archived log gives.</summary>
    public static SessionIdentity OfArchivedSession(RecorderContext context, string id)
    {
        var path = Path.Combine(context.Store.SessionDirectory(id), RawArchive.LogFileName);
        if (!File.Exists(path)) return new SessionIdentity(id, null);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var head = new byte[(int)Math.Min(stream.Length, HeadSize)];
        var read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        return new SessionIdentity(id, Identify(head.AsSpan(0, read), complete: true, context.Culture, context.Zone)?.StartedAt);
    }

    private static string Name(DateTime local) => local.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
}
