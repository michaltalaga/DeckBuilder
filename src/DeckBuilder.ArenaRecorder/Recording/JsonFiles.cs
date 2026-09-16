using System.Buffers;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DeckBuilder.ArenaRecorder.Recording;

/// <summary>How the recorder reads and writes JSON.</summary>
public static class JsonFiles
{
    public static readonly JsonDocumentOptions DocumentOptions = new() { MaxDepth = 256 };

    // Relaxed escaping keeps player names, card text and "<==" readable in the files.
    public static readonly JsonWriterOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, MaxDepth = 256 };
    public static readonly JsonWriterOptions Indented = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, MaxDepth = 256, Indented = true, NewLine = "\n" };

    public static byte[] ToBytes(Action<Utf8JsonWriter> write, bool indented = false)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, indented ? Indented : Compact)) write(writer);
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Writes the file next to its final name first, so readers never see half a file.</summary>
    public static void WriteAtomically(string path, Action<Utf8JsonWriter> write)
        => WriteFile(path, stream =>
        {
            using var writer = new Utf8JsonWriter(stream, Indented);
            write(writer);
        });

    /// <summary>
    /// Writes an indented object whose last property is an array of compact JSON values, one per
    /// line, so a file with thousands of events stays readable line by line.
    /// </summary>
    public static void WriteAtomically(string path, Action<Utf8JsonWriter> writeProperties, string arrayName, IReadOnlyList<byte[]> items)
        => WriteFile(path, stream =>
        {
            var head = ToBytes(writer =>
            {
                writer.WriteStartObject();
                writeProperties(writer);
                writer.WriteEndObject();
            }, indented: true);
            var body = head.AsSpan(0, head.AsSpan().LastIndexOf((byte)'}')).TrimEnd("\n "u8);
            stream.Write(body);
            stream.Write(body.Length > 1 ? ",\n  \""u8 : "\n  \""u8);
            stream.Write(System.Text.Encoding.UTF8.GetBytes(arrayName));
            stream.Write("\": ["u8);
            for (var i = 0; i < items.Count; i++)
            {
                stream.Write(i == 0 ? "\n    "u8 : ",\n    "u8);
                stream.Write(items[i]);
            }
            stream.Write(items.Count == 0 ? "]\n}\n"u8 : "\n  ]\n}\n"u8);
        });

    private static void WriteFile(string path, Action<Stream> write)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
        {
            write(stream);
        }
        File.Move(temp, path, overwrite: true);
    }

    public static void WriteTime(this Utf8JsonWriter writer, string name, DateTimeOffset? value)
    {
        if (value is { } time) writer.WriteString(name, Parsing.LogTimestamps.Format(time));
    }

    public static void WriteOptional(this Utf8JsonWriter writer, string name, string? value)
    {
        if (value is not null) writer.WriteString(name, value);
    }
}

/// <summary>An append-only JSON Lines file: one compact JSON value per line.</summary>
public sealed class JsonLinesWriter : IDisposable
{
    private readonly FileStream _stream;

    public JsonLinesWriter(string path, bool append)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _stream = new FileStream(path, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 65536);
    }

    public void Write(ReadOnlySpan<byte> json)
    {
        _stream.Write(json);
        _stream.WriteByte((byte)'\n');
    }

    public void Write(Action<Utf8JsonWriter> write) => Write(JsonFiles.ToBytes(write));

    public void Flush() => _stream.Flush();

    public void Dispose() => _stream.Dispose();
}
