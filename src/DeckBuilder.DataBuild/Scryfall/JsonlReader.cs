using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace DeckBuilder.DataBuild.Scryfall;

/// <summary>Streams objects from a JSONL file (optionally gzipped); a legacy top-level JSON array is streamed as well.</summary>
public static class JsonlReader
{
    public static async IAsyncEnumerable<T> ReadAsync<T>(string path, JsonTypeInfo<T> typeInfo, [EnumeratorCancellation] CancellationToken ct = default)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true);
        Stream stream = file;
        var magic = new byte[2];
        var read = await file.ReadAsync(magic, ct);
        file.Position = 0;
        if (read == 2 && magic[0] == 0x1f && magic[1] == 0x8b)
            stream = new GZipStream(file, CompressionMode.Decompress);

        await using (stream)
        {
            var buffered = new BufferedStream(stream, 1 << 16);
            var first = buffered.ReadByte();
            while (first == ' ' || first == '\n' || first == '\r' || first == '\t' || first == 0xEF || first == 0xBB || first == 0xBF)
                first = buffered.ReadByte();
            if (first < 0) yield break;

            if (first == '[')
            {
                // Legacy JSON array: prepend the consumed '[' and stream elements.
                var combined = new ConcatStream(new MemoryStream(new[] { (byte)'[' }), buffered);
                await foreach (var item in JsonSerializer.DeserializeAsyncEnumerable(combined, typeInfo, ct))
                {
                    if (item is not null) yield return item;
                }
                yield break;
            }

            var pending = new MemoryStream();
            pending.WriteByte((byte)first);
            var combinedLines = new ConcatStream(new MemoryStream(pending.ToArray()), buffered);
            using var reader = new StreamReader(combinedLines, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 1 << 16);
            while (await reader.ReadLineAsync(ct) is { } line)
            {
                if (line.Length == 0 || line[0] != '{') continue;
                var item = JsonSerializer.Deserialize(line, typeInfo);
                if (item is not null) yield return item;
            }
        }
    }

    private sealed class ConcatStream : Stream
    {
        private readonly Stream _first;
        private readonly Stream _second;
        private bool _firstDone;

        public ConcatStream(Stream first, Stream second)
        {
            _first = first;
            _second = second;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (!_firstDone)
            {
                var n = _first.Read(buffer, offset, count);
                if (n > 0) return n;
                _firstDone = true;
            }
            return _second.Read(buffer, offset, count);
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!_firstDone)
            {
                var n = await _first.ReadAsync(buffer, cancellationToken);
                if (n > 0) return n;
                _firstDone = true;
            }
            return await _second.ReadAsync(buffer, cancellationToken);
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
