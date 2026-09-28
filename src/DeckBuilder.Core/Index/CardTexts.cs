using System.IO.Compression;
using System.Text.Json;

namespace DeckBuilder.Core.Index;

/// <summary>
/// Rules text of every card by card id (<c>texts.json.gz</c>, a JSON array of strings): what the Claude features show the model,
/// so it reads the cards instead of recalling them. Multi-face cards list each face as "Name {cost} (type) P/T: text", joined by "\n// ".
/// </summary>
public sealed class CardTexts
{
    public static readonly CardTexts Empty = new([]);

    private readonly string[] _texts;

    public CardTexts(string[] texts)
    {
        _texts = texts;
    }

    public int Count => _texts.Length;

    public string Get(int cardId) => cardId >= 0 && cardId < _texts.Length ? _texts[cardId] : "";

    /// <summary>The uncompressed JSON (what the index version hashes).</summary>
    public byte[] ToJson() => JsonSerializer.SerializeToUtf8Bytes(_texts, IndexJsonContext.Default.StringArray);

    public static byte[] Gzip(byte[] json)
    {
        using var output = new MemoryStream(json.Length / 3);
        using (var gzip = new GZipStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
            gzip.Write(json);
        return output.ToArray();
    }

    public static CardTexts ReadGzip(Stream compressed)
    {
        using var gzip = new GZipStream(compressed, CompressionMode.Decompress, leaveOpen: true);
        return new CardTexts(JsonSerializer.Deserialize(gzip, IndexJsonContext.Default.StringArray) ?? []);
    }
}
