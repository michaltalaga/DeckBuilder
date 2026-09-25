using System.Buffers.Binary;
using System.Text;

namespace DeckBuilder.ArenaReader.Mono;

/// <summary>Unreadable memory, or data that does not have the shape the reader expects.</summary>
public sealed class MonoReadException(string message) : Exception(message);

/// <summary>Little-endian reads of 64-bit pointers, integers and strings from another process.</summary>
internal sealed class MonoMemory(IProcessMemory process)
{
    private const int PageSize = 4096;
    private const int StringChunk = 64;
    private const int MaxString = 1024;

    public bool TryRead(long address, Span<byte> buffer) => process.TryRead(address, buffer);

    public byte[] Read(long address, int count)
    {
        var buffer = new byte[count];
        Fill(address, buffer);
        return buffer;
    }

    public long Pointer(long address)
    {
        Span<byte> buffer = stackalloc byte[8];
        Fill(address, buffer);
        return BinaryPrimitives.ReadInt64LittleEndian(buffer);
    }

    public int Int32(long address)
    {
        Span<byte> buffer = stackalloc byte[4];
        Fill(address, buffer);
        return BinaryPrimitives.ReadInt32LittleEndian(buffer);
    }

    public ushort UInt16(long address)
    {
        Span<byte> buffer = stackalloc byte[2];
        Fill(address, buffer);
        return BinaryPrimitives.ReadUInt16LittleEndian(buffer);
    }

    public byte Byte(long address)
    {
        Span<byte> buffer = stackalloc byte[1];
        Fill(address, buffer);
        return buffer[0];
    }

    /// <summary>A NUL-terminated UTF-8 string.</summary>
    public string String(long address)
    {
        Span<byte> bytes = stackalloc byte[MaxString];
        var length = 0;
        while (length < MaxString)
        {
            var at = address + length;
            // Never read across a page boundary: a short string may end right before an unmapped page.
            var count = (int)Math.Min(Math.Min(StringChunk, MaxString - length), PageSize - (at & (PageSize - 1)));
            var chunk = bytes.Slice(length, count);
            Fill(at, chunk);
            var end = chunk.IndexOf((byte)0);
            if (end >= 0) return Encoding.UTF8.GetString(bytes[..(length + end)]);
            length += count;
        }
        throw new MonoReadException($"No end of string within {MaxString} bytes at 0x{address:X}.");
    }

    /// <summary>True when the NUL-terminated string at <paramref name="address"/> is exactly <paramref name="expected"/> (UTF-8).</summary>
    public bool StringIs(long address, ReadOnlySpan<byte> expected)
    {
        Span<byte> buffer = stackalloc byte[expected.Length + 1];
        if (process.TryRead(address, buffer)) return buffer[^1] == 0 && buffer[..^1].SequenceEqual(expected);
        // A shorter string may end before an unmapped page.
        return Encoding.UTF8.GetBytes(String(address)).AsSpan().SequenceEqual(expected);
    }

    private void Fill(long address, Span<byte> buffer)
    {
        if (!process.TryRead(address, buffer)) throw new MonoReadException($"Cannot read {buffer.Length} bytes at 0x{address:X}.");
    }
}
