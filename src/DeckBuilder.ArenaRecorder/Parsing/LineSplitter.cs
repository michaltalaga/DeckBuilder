using System.Text;

namespace DeckBuilder.ArenaRecorder.Parsing;

/// <summary>One complete line of the log, without its line break.</summary>
/// <param name="Text">The decoded text.</param>
/// <param name="Number">1-based line number in the log.</param>
/// <param name="Offset">Byte offset of the first character in the log.</param>
/// <param name="ObservedAt">When the recorder read the chunk that completed the line, for live reads only.</param>
public readonly record struct LogLine(string Text, long Number, long Offset, DateTimeOffset? ObservedAt);

/// <summary>
/// Turns the bytes of a log, fed in arbitrary chunks, into complete lines. A line is only
/// emitted once its line break has been read, so a line Arena is still writing waits for
/// the next chunk; <see cref="Flush"/> emits the unterminated tail at the end of a log.
/// </summary>
public sealed class LineSplitter
{
    private byte[] _pending = new byte[4096];
    private int _pendingLength;
    private long _pendingOffset;
    private long _consumed;
    private long _lineNumber;

    /// <summary>Total bytes fed so far.</summary>
    public long Consumed => _consumed;

    /// <summary>Lines emitted so far.</summary>
    public long Lines => _lineNumber;

    public void Feed(ReadOnlySpan<byte> chunk, DateTimeOffset? observedAt, Action<LogLine> onLine)
    {
        var chunkOffset = _consumed;
        _consumed += chunk.Length;
        var start = 0;
        while (start < chunk.Length)
        {
            var newline = chunk[start..].IndexOf((byte)'\n');
            if (newline < 0) break;
            var segment = chunk.Slice(start, newline);
            if (_pendingLength > 0)
            {
                Append(segment);
                Emit(_pending.AsSpan(0, _pendingLength), _pendingOffset, observedAt, onLine);
                _pendingLength = 0;
            }
            else
            {
                Emit(segment, chunkOffset + start, observedAt, onLine);
            }
            start += newline + 1;
        }
        if (start < chunk.Length)
        {
            if (_pendingLength == 0) _pendingOffset = chunkOffset + start;
            Append(chunk[start..]);
        }
    }

    /// <summary>Emits the bytes after the last line break, if any, as the final line.</summary>
    public void Flush(DateTimeOffset? observedAt, Action<LogLine> onLine)
    {
        if (_pendingLength == 0) return;
        Emit(_pending.AsSpan(0, _pendingLength), _pendingOffset, observedAt, onLine);
        _pendingLength = 0;
    }

    private void Append(ReadOnlySpan<byte> bytes)
    {
        if (_pendingLength + bytes.Length > _pending.Length)
            Array.Resize(ref _pending, Math.Max(_pending.Length * 2, _pendingLength + bytes.Length));
        bytes.CopyTo(_pending.AsSpan(_pendingLength));
        _pendingLength += bytes.Length;
    }

    private void Emit(ReadOnlySpan<byte> bytes, long offset, DateTimeOffset? observedAt, Action<LogLine> onLine)
    {
        if (bytes.Length > 0 && bytes[^1] == (byte)'\r') bytes = bytes[..^1];
        _lineNumber++;
        if (_lineNumber == 1 && bytes.StartsWith("﻿"u8)) bytes = bytes[3..];
        onLine(new LogLine(Encoding.UTF8.GetString(bytes), _lineNumber, offset, observedAt));
    }
}
