using System.Globalization;
using System.Text.Json;

namespace DeckBuilder.ArenaRecorder.Recording;

/// <summary>
/// The source of truth of a session: a byte-for-byte copy of Player.log (Arena overwrites the
/// original at every start) plus reads.jsonl, which says when each live chunk was read. Every
/// other recorded file is derived from these two and can be rebuilt from them.
/// </summary>
public sealed class RawArchive : IDisposable
{
    public const string LogFileName = "Player.log";
    public const string ReadsFileName = "reads.jsonl";
    public const int HeadSize = 64 * 1024;

    private readonly string _logPath;
    private readonly string _readsPath;
    private readonly FileStream _log;
    private readonly JsonLinesWriter _reads;
    private readonly byte[] _head = new byte[HeadSize];

    public RawArchive(string directory)
    {
        Directory.CreateDirectory(directory);
        _logPath = Path.Combine(directory, LogFileName);
        _readsPath = Path.Combine(directory, ReadsFileName);
        _log = new FileStream(_logPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 65536);
        _log.ReadAtLeast(_head, (int)Math.Min(_log.Length, HeadSize), throwOnEndOfStream: false);
        _log.Seek(0, SeekOrigin.End);
        _reads = new JsonLinesWriter(_readsPath, append: true);
    }

    /// <summary>Bytes archived so far.</summary>
    public long Length => _log.Length;

    /// <summary>The first bytes of the archived log (up to <see cref="HeadSize"/>), to recognise the same log again.</summary>
    public ReadOnlySpan<byte> Head => _head.AsSpan(0, (int)Math.Min(Length, HeadSize));

    public void Append(ReadOnlySpan<byte> bytes, DateTimeOffset? observedAt)
    {
        if (bytes.Length == 0) return;
        var offset = _log.Length;
        if (offset < HeadSize) bytes[..(int)Math.Min(bytes.Length, HeadSize - offset)].CopyTo(_head.AsSpan((int)offset));
        _log.Write(bytes);
        if (observedAt is not { } at) return;
        var length = bytes.Length;
        _reads.Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("offset", offset);
            writer.WriteNumber("length", length);
            writer.WriteTime("observedAt", at);
            writer.WriteEndObject();
        });
    }

    public void Flush()
    {
        _log.Flush();
        _reads.Flush();
    }

    /// <summary>Feeds the archived bytes back in order, each chunk with the time it was read live (or null).</summary>
    public void Replay(Action<ReadOnlySpan<byte>, DateTimeOffset?> sink)
    {
        Flush();
        var length = Length;
        var buffer = new byte[1024 * 1024];
        using var stream = new FileStream(_logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
        long position = 0;
        foreach (var (offset, count, at) in ReadRecords(length))
        {
            if (offset > position) Copy(stream, buffer, offset - position, null, sink);
            Copy(stream, buffer, count, at, sink);
            position = offset + count;
        }
        if (length > position) Copy(stream, buffer, length - position, null, sink);
    }

    public void Dispose()
    {
        _log.Dispose();
        _reads.Dispose();
    }

    /// <summary>Read records within the first <paramref name="limit"/> bytes, in order and without overlaps.</summary>
    private List<(long Offset, long Count, DateTimeOffset At)> ReadRecords(long limit)
    {
        var records = new List<(long, long, DateTimeOffset)>();
        using var stream = new FileStream(_readsPath, FileMode.OpenOrCreate, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        long covered = 0;
        while (reader.ReadLine() is { } line)
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                var offset = root.GetProperty("offset").GetInt64();
                var count = root.GetProperty("length").GetInt64();
                var at = DateTimeOffset.Parse(root.GetProperty("observedAt").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
                if (offset < covered || offset >= limit || count <= 0) continue;
                count = Math.Min(count, limit - offset);
                records.Add((offset, count, at));
                covered = offset + count;
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
            {
                // A torn last line after a crash: the bytes it described replay without a live time.
            }
        }
        return records;
    }

    private static void Copy(Stream stream, byte[] buffer, long count, DateTimeOffset? at, Action<ReadOnlySpan<byte>, DateTimeOffset?> sink)
    {
        while (count > 0)
        {
            var read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, count));
            if (read == 0) return;
            sink(buffer.AsSpan(0, read), at);
            count -= read;
        }
    }
}
