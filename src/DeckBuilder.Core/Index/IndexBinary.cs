using System.IO.Compression;
using System.Text;

namespace DeckBuilder.Core.Index;

/// <summary>
/// Compact binary encoding of <see cref="IndexDocument"/>: varints for numbers, string tables for repetitive columns.
/// Parses several times faster than JSON in the WebAssembly interpreter and is shipped gzipped so no host needs to compress it.
/// </summary>
public static class IndexBinary
{
    private static readonly byte[] Magic = "DBIX"u8.ToArray();
    /// <summary>
    /// 2 added the rating columns, 3 the Arena rarity column, 4 dropped the tag and rating columns; older files still load (without what
    /// they lack, and with what 4 dropped skipped).
    /// </summary>
    private const int FormatVersion = 4;

    public static byte[] Write(IndexDocument doc)
    {
        using var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            w.Write(Magic);
            w.Write(FormatVersion);
            w.Write(doc.Schema);
            w.Write(doc.Version);
            w.Write(doc.Count);
            WriteStrings(w, doc.Name);
            WriteStringTable(w, doc.ManaCost);
            WriteInts(w, doc.Cmc);
            WriteInts(w, doc.Mv);
            WriteInts(w, doc.Types);
            WriteStringTable(w, doc.TypeLine);
            WriteInts(w, doc.Colors);
            WriteInts(w, doc.Identity);
            WriteInts(w, doc.Produced);
            WriteInts(w, doc.Legal);
            WriteInts(w, doc.Rarity);
            WriteInts(w, doc.Power);
            WriteInts(w, doc.Toughness);
            WriteInts(w, doc.Rank);
            WriteStringTable(w, doc.Set);
            WriteStrings(w, doc.Number);
            WriteInts(w, doc.Layout);
            WriteInts(w, doc.FaceOff);
            WriteStrings(w, doc.FaceName);
            WriteStringTable(w, doc.FaceCost);
            WriteStringTable(w, doc.FaceType);
            WriteInts(w, doc.ArenaRarity);
        }
        return stream.ToArray();
    }

    public static IndexDocument Read(byte[] bytes) => Read(new MemoryStream(bytes));

    public static IndexDocument Read(Stream stream)
    {
        using var r = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        var magic = r.ReadBytes(4);
        if (!magic.AsSpan().SequenceEqual(Magic)) throw new InvalidDataException("Not a DeckBuilder card index.");
        var format = r.ReadInt32();
        if (format is < 1 or > FormatVersion) throw new InvalidDataException($"Unsupported card index format {format}.");
        var doc = new IndexDocument
        {
            Schema = r.ReadInt32(),
            Version = r.ReadString(),
            Count = r.ReadInt32(),
        };
        doc.Name = ReadStrings(r);
        doc.ManaCost = ReadStringTable(r);
        doc.Cmc = ReadInts(r);
        doc.Mv = ReadInts(r);
        doc.Types = ReadInts(r);
        doc.TypeLine = ReadStringTable(r);
        doc.Colors = ReadInts(r);
        doc.Identity = ReadInts(r);
        doc.Produced = ReadInts(r);
        doc.Legal = ReadInts(r);
        doc.Rarity = ReadInts(r);
        doc.Power = ReadInts(r);
        doc.Toughness = ReadInts(r);
        doc.Rank = ReadInts(r);
        doc.Set = ReadStringTable(r);
        doc.Number = ReadStrings(r);
        doc.Layout = ReadInts(r);
        doc.FaceOff = ReadInts(r);
        doc.FaceName = ReadStrings(r);
        doc.FaceCost = ReadStringTable(r);
        doc.FaceType = ReadStringTable(r);
        if (format < 4)
        {
            // Tags (offsets, values), then from format 2 the ratings (rating, fit keys, fit): no longer used.
            ReadInts(r);
            ReadInts(r);
            if (format >= 2)
            {
                ReadInts(r);
                ReadStrings(r);
                ReadInts(r);
            }
        }
        if (format >= 3) doc.ArenaRarity = ReadInts(r);
        return doc;
    }

    public static byte[] WriteGzip(IndexDocument doc)
    {
        var raw = Write(doc);
        using var output = new MemoryStream(raw.Length / 2);
        using (var gzip = new GZipStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
            gzip.Write(raw);
        return output.ToArray();
    }

    public static IndexDocument ReadGzip(Stream compressed)
    {
        using var gzip = new GZipStream(compressed, CompressionMode.Decompress, leaveOpen: true);
        using var buffer = new MemoryStream();
        gzip.CopyTo(buffer);
        buffer.Position = 0;
        return Read(buffer);
    }

    private static void WriteInts(BinaryWriter w, int[] values)
    {
        w.Write7BitEncodedInt(values.Length);
        foreach (var v in values) w.Write7BitEncodedInt(ZigZag(v));
    }

    private static int[] ReadInts(BinaryReader r)
    {
        var n = r.Read7BitEncodedInt();
        var values = new int[n];
        for (var i = 0; i < n; i++) values[i] = UnZigZag(r.Read7BitEncodedInt());
        return values;
    }

    private static void WriteStrings(BinaryWriter w, string[] values)
    {
        w.Write7BitEncodedInt(values.Length);
        foreach (var v in values) w.Write(v);
    }

    private static string[] ReadStrings(BinaryReader r)
    {
        var n = r.Read7BitEncodedInt();
        var values = new string[n];
        for (var i = 0; i < n; i++) values[i] = r.ReadString();
        return values;
    }

    /// <summary>Distinct strings once, then one index per element (type lines, mana costs and set codes repeat heavily).</summary>
    private static void WriteStringTable(BinaryWriter w, string[] values)
    {
        var table = new Dictionary<string, int>(StringComparer.Ordinal);
        var ordered = new List<string>();
        var indexes = new int[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            if (!table.TryGetValue(values[i], out var id))
            {
                id = ordered.Count;
                table[values[i]] = id;
                ordered.Add(values[i]);
            }
            indexes[i] = id;
        }
        w.Write7BitEncodedInt(ordered.Count);
        foreach (var s in ordered) w.Write(s);
        w.Write7BitEncodedInt(indexes.Length);
        foreach (var id in indexes) w.Write7BitEncodedInt(id);
    }

    private static string[] ReadStringTable(BinaryReader r)
    {
        var tableSize = r.Read7BitEncodedInt();
        var table = new string[tableSize];
        for (var i = 0; i < tableSize; i++) table[i] = r.ReadString();
        var n = r.Read7BitEncodedInt();
        var values = new string[n];
        for (var i = 0; i < n; i++) values[i] = table[r.Read7BitEncodedInt()];
        return values;
    }

    private static int ZigZag(int v) => (v << 1) ^ (v >> 31);

    private static int UnZigZag(int e) => (int)((uint)e >> 1) ^ -(e & 1);
}
